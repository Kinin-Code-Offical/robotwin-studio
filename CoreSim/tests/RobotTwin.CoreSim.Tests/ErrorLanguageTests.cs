using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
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
                    if (text == null && more.Length > 0) (text, more) = FirstArgument(more + ")", 0);   // [api-metin] a code first, then what it says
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
                foreach (Match m in Regex.Matches(code, @"\b(?:Notes|notes|LoadNotes|Warnings|Errors|Assumptions)\.Add\(\(?|(?<=if \([^;]*)\blist\.Add\((?=[$""])|\bNote\((?=[$""s])"))
                {
                    int at = m.Index + m.Length;
                    var format = Regex.Match(code.Substring(at, Math.Min(80, code.Length - at)), @"^string\.Format\([A-Za-z.]+,\s*(?="")");
                    foreach (string way in Ways(Argument(code, at + format.Length)))
                    {
                        string? text = FirstArgument(way + ")", 0).Text;
                        if (text == null || !Turkish.IsMatch(text)) continue;
                        text = Regex.Replace(text, @"\{[0-9]+(?::[^}]*)?\}", "7");
                        read++;
                        string english = CatalogueEnglish.Say(text);
                        if (Turkish.IsMatch(english) || english == text)
                            lacking.Add($"{Path.GetFileName(file)}:{code.Take(m.Index).Count(c => c == '\n') + 1}: {text} -> {english}");
                    }
                }
            }

            _out.WriteLine(read + " notes read");
            foreach (string l in lacking) _out.WriteLine("LACKS " + l);
            Assert.True(read > 120, "only " + read + " notes were found");
            Assert.Empty(lacking);
        }

        /// <summary>[api-metin] The code of the argument that begins at <paramref name="at"/>.</summary>
        private static string Argument(string code, int at)
        {
            int depth = 0;
            for (int i = at; i < code.Length; i++)
            {
                if (code[i] == '"') i = PastText(code, i);
                else if (code[i] == '(' || code[i] == '[') depth++;
                else if (depth == 0 && (code[i] == ')' || code[i] == ',')) return code.Substring(at, i - at);
                else if (code[i] == ')' || code[i] == ']') depth--;
            }

            return string.Empty;
        }

        /// <summary>[api-metin] An argument with a choice in it ("… " + (held ? "a" : "b")) both ways, and so on for each choice.</summary>
        private static IEnumerable<string> Ways(string argument)
        {
            var open = new Stack<int>();
            for (int i = 0; i < argument.Length; i++)
            {
                if (argument[i] == '"') i = PastText(argument, i);
                else if (argument[i] == '(') open.Push(i);
                else if (argument[i] == ')') open.Pop();
                else if (argument[i] == '?' && i + 1 < argument.Length && argument[i + 1] == ' ' && argument[i - 1] == ' ')
                {
                    int from = open.Count > 0 ? open.Peek() + 1 : 0, depth = 0, colon = -1, to = i + 1;
                    for (; to < argument.Length; to++)
                    {
                        if (argument[to] == '"') to = PastText(argument, to);
                        else if (argument[to] == '(') depth++;
                        else if (argument[to] == ')' && depth-- == 0) break;
                        else if (argument[to] == ':' && depth == 0 && colon < 0) colon = to;
                    }

                    if (colon < 0) break;
                    string before = argument.Substring(0, from == 0 ? 0 : from - 1), after = to < argument.Length ? argument.Substring(to + 1) : string.Empty;
                    return new[] { argument.Substring(i + 1, colon - i - 1), argument.Substring(colon + 1, to - colon - 1) }.SelectMany(x => Ways(before + x.Trim() + after));
                }
            }

            return new[] { argument };
        }

        /// <summary>The closing quote of the text that opens at <paramref name="i"/>, past what is put into it.</summary>
        private static int PastText(string code, int i)
        {
            bool filled = i > 0 && code[i - 1] == '$';
            for (i++; i < code.Length && code[i] != '"'; i++)
            {
                if (code[i] == '\\') i++;
                else if (filled && code[i] == '{' && code[i + 1] == '{') i++;
                else if (filled && code[i] == '{') i = PastHole(code, i, new StringBuilder());
            }

            return i;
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
                if (depth == 0 && (c == ')' || c == ',')) return (any ? sb.ToString() : null, c == ',' ? code.Substring(i + 1, Math.Min(900, code.Length - i - 1)) : string.Empty);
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

        /// <summary>[api-metin] A line made of remarks, or of things and how many times each was found: every one of them is said.</summary>
        [Theory]
        [InlineData("Kontrollü empedans istenmedi; katman yapısından hesaplanan: Default (0.3 mm): dış 123 Ω · Power (0.8 mm): dış 91 Ω", "Default (0.3 mm): outer 123 Ω · Power (0.8 mm): outer 91 Ω")]
        [InlineData("Kontrollü empedans istenmedi; katman yapısından hesaplanan: A (0.3 mm): dış 123 Ω, iç 60 Ω · B (0.8 mm): dış 91 Ω, iç 40 Ω · D+/D-: fark 90 Ω (0.2 mm aralık)", "B (0.8 mm): outer 91 Ω, inner 40 Ω")]
        [InlineData("0 hata, 2 uyarı (Serigrafi kenarda ×1, Serigrafi çakışması ×1)", "0 errors, 2 warnings (Silkscreen at the edge ×1, Silkscreen overlap ×1)")]
        [InlineData("3 hata, 0 uyarı (Kutu ×3)", "3 errors, 0 warnings (Box ×3)")]
        [InlineData("0 hata, 1 uyarı (Kısa devre ×1) · 4 işaret kabul edilmiş ya da denetlenmiyor", "0 errors, 1 warnings (Short circuit ×1) · 4 markers accepted or not checked")]
        public void EveryRemarkOfALineIsSaid(string turkish, string english)
        {
            string said = CatalogueEnglish.Say(turkish);
            _out.WriteLine(said);
            Assert.Contains(english, said);
            Assert.DoesNotMatch(new Regex("[çğışÇĞİŞ]"), said);
        }

        /// <summary>"Erkek Header 1×4" was its own English: the pack had the size half written out. A part's English name is its name only where that is no Turkish.</summary>
        [Fact]
        public void EveryPartsNameThatHasAnEnglishIsTold()
        {
            var lib = PartLibrary.Default;
            bool Ours(string id) => !id.StartsWith("user-", StringComparison.Ordinal);   // (another class may have put a part of its own in, just then)
            var names = lib.Parts.Where(p => Ours(p.Id)).Select(p => p.Name).Concat(lib.Presets.Where(p => Ours(p.Id) && Ours(p.PartId)).Select(p => p.Name)).Distinct().ToList();
            Assert.True(names.Count > 400, names.Count.ToString());
            Assert.Empty(names.Where(n => CatalogueEnglish.Of(n) != CatalogueEnglish.Say(n)));
            Assert.Equal("Male Header 1×4", CatalogueEnglish.Of("Erkek Header 1×4"));
        }

        /// <summary>
        /// A short word in a sentence's place was taken for a name: "Output U1.OUT connected directly toprağa". What the engine puts
        /// there is said; a net called "alt" or an area called "Kutu" stays as it was given.
        /// </summary>
        [Theory]
        [InlineData("U1.OUT çıkışı doğrudan toprağa bağlı — çıkış kısa devre.", "Output U1.OUT connected directly to ground — output short circuit.")]
        [InlineData("U1.OUT çıkışı doğrudan besleme çıkışına (V1.+) bağlı — çıkış kısa devre.", "Output U1.OUT connected directly to a supply output (V1.+) — output short circuit.")]
        [InlineData("VCC yolu yasak bölge içinde (yol yasak) · Üst bakır", "VCC track inside rule area (tracks forbidden) · Top copper")]
        [InlineData("alt yolu 'Kutu' içinde (yol yasak) · İç 2", "alt track inside 'Kutu' (tracks forbidden) · Inner 2")]
        [InlineData("U1 yasak bölge içinde (parça yasak)", "U1 inside rule area (parts forbidden)")]
        [InlineData("GND dolgusu (Alt bakır) henüz doldurulmadı", "GND fill (Bottom copper) hasn't been filled yet")]
        [InlineData("alt viası ↔ montaj deliği: 0.1 mm (en az 0.25 mm)", "alt via ↔ mounting hole: 0.1 mm (min 0.25 mm)")]
        [InlineData("R1 öbür yüze alındı: alt", "R1 moved to the bottom side")]
        [InlineData("(hatsız): 3 yol ya da via yer veya ölçü değiştirdi", "(no net): 3 tracks or vias changed place or size")]
        [InlineData("Sınır tabaka (rüzgârda topluluk, 5 m/s, 100 mm boyunca) ≈ 2 mm, en az iki hücre (y+ ≈ 3).", "Boundary layer (the assembly in the wind, 5 m/s, over 100 mm) ≈ 2 mm, at least two cells (y+ ≈ 3).")]
        public void WhatTheEnginePutsIntoASentenceIsSaidToo(string turkish, string english) => Assert.Equal(english, CatalogueEnglish.Say(turkish));

        /// <summary>
        /// Two places side by side were parted at the first space: a board named "Kol 2" that fell to 4.2 V was "Kol fell to 2 4,2 V",
        /// and a board past the wall "sticks duvardan 54,32 mm past sağ". What stands before a unit is a number. Things counted
        /// are said each by itself, and a mark inside brackets parts no remarks.
        /// </summary>
        [Theory]
        [InlineData("Kol 2 4,2 V'a düştü, çalışma sınırının altında (en az 5 V)", "Kol 2 fell to 4,2 V, below its operating limit (at least 5 V)")]
        [InlineData("Kol 2 80 °C'de tuttuğunu bıraktı", "Kol 2 let go at 80 °C")]
        [InlineData("Kart sağ duvardan 54,32 mm taşıyor", "The board sticks 54,32 mm past the right wall")]
        [InlineData("R1 sağ duvara 6,02 mm giriyor", "R1 goes 6,02 mm into the right wall")]
        [InlineData("R1 üst duvara 6,02 mm giriyor (oradaki açıklık gövdesini almıyor)", "R1 goes 6,02 mm into the top wall (the opening there does not take its body)")]
        [InlineData("R2 sol duvara 11,3 mm kalıyor (pay 16,4 mm)", "R2 is 11,3 mm from the left wall (margin 16,4 mm)")]
        [InlineData("5 uyarı (DFT · Test erişimi yok ×4, DFM · Asit tuzağı ×1) · test erişimi %0", "5 warnings (DFT · No test access ×4, DFM · Acid trap ×1) · test access 0%")]
        [InlineData("3 hata, 1 uyarı (Kart kenarı ×2, Yol-ped aralığı ×1, Serigrafi pedde ×1)", "3 errors, 1 warnings (Board edge ×2, Track-to-pad clearance ×1, Silkscreen on pad ×1)")]
        [InlineData("PCBWay (2 kat, 1 oz): 7 yerde sınır aşılıyor; ilki: Kart kenarı: GND viası kenara -0,04 mm", "")]
        public void PlacesSideBySideArePartedWhereTheNumberBegins(string turkish, string english)
        {
            string said = CatalogueEnglish.Say(turkish);
            if (english.Length > 0) Assert.Equal(english, said);
            else Assert.DoesNotContain("Kart kenarı", said);
        }

        /// <summary>A material nobody knows was answered with a list half in Turkish, some of them twice; each is told once in English, and every one told is taken.</summary>
        [Fact]
        public void TheMaterialsToldAreInEnglishAndAreTaken()
        {
            using var s = new ApiSession();
            s.Handle("{\"id\":1,\"method\":\"world.load\",\"params\":{\"example\":\"empty\",\"firmware\":false}}");
            JsonNode Add(string material) => JsonNode.Parse(s.Handle("{\"id\":2,\"method\":\"world.edit\",\"params\":{\"ops\":[{\"op\":\"add_body\",\"shape\":\"box\",\"material\":\"" + material + "\"}]}}")!)!;
            string told = (string)Add("unobtainium")["error"]!["message"]!;
            var names = told.Substring(told.IndexOf("(known: ", StringComparison.Ordinal) + 8).TrimEnd(')').Split(new[] { ", " }, StringSplitOptions.None);
            Assert.True(names.Length > 30, told);
            Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Empty(names.Where(n => n.Any(c => "çğışöüÇĞİŞÖÜ".IndexOf(c) >= 0)));
            Assert.Empty(names.Where(n => Add(n)["error"] != null));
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
