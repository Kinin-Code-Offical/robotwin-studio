using System.Linq;
using System.Text.RegularExpressions;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Tests;

/// <summary>[lang] Language packs: exact texts, patterns with numbers and names, several lines, and the built-in English pack.</summary>
[Collection("Lang")]   // the language in use is one for the whole process: tests that load packs run one after another
public class LangTests
{
    private const string Pack = """
    {
      "language": "English",
      "strings": { "Ayarlar": "Settings", "açık": "open", "Kaydedildi.": "Saved.", "Dünyayı çalıştır": "Run the world" },
      "patterns": {
        "{world.Objects.Count} parça · {cables} kablo": "{0} parts · {1} cables",
        "Kapı {state}": "Door {0}",
        "Servo açısı: {s.AngleDeg:0.0}°": "Servo angle: {0}°"
      }
    }
    """;

    [Fact]
    public void ExactTextsAndPatternsAreTranslated()
    {
        Lang.LoadJson("en", Pack);
        try
        {
            Assert.Equal("Settings", Lang.T("Ayarlar"));
            // a section's fold arrow stays, its words are translated
            Assert.Equal("▸ Settings", Lang.T("▸ Ayarlar"));
            Assert.Equal("▾ Settings", Lang.T("▾ Ayarlar"));
            Assert.Equal("8 parts · 7 cables", Lang.T("8 parça · 7 kablo"));
            Assert.Equal("Servo angle: 92,5°", Lang.T("Servo açısı: 92,5°"));
            // A pattern's parts are translated too when the pack has them.
            Assert.Equal("Door open", Lang.T("Kapı açık"));
            // Several lines: line by line.
            Assert.Equal("Settings\nSaved.", Lang.T("Ayarlar\nKaydedildi."));
            // Unknown texts stay as they are.
            Assert.Equal("Bilinmeyen metin", Lang.T("Bilinmeyen metin"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void NamesTheUserGaveAndFileNamesStayAsWritten()
    {
        // [lang] a part named "Kol 1" stood as "Arm 1" (a pattern of templates' names), its file in a status too
        Lang.LoadJson("en", """{ "strings": { "Zıpkın": "Harpoon", "Yeniden adlandırıldı": "Renamed", "parça": "parts" }, "patterns": { "Kol {n}": "Arm {0}", "{a}: {b}": "{0}: {1}", "{a} · {b}": "{0} · {1}" } }""");
        try
        {
            Assert.Equal("Arm 1", Lang.T("Kol 1"));   // a template's object, as before
            Assert.Equal("Kol 1.rwmodel", Lang.T("Kol 1.rwmodel"));
            Assert.Equal("Renamed: Kol 1.rwmodel", Lang.T("Yeniden adlandırıldı: Kol 1.rwmodel"));
            // a text joined from parts that ends in a file's name is still translated part by part
            Assert.Equal("parts · Circuit.rwproj", Lang.T("parça · Circuit.rwproj"));
            // a name marked as the user's, and a name registered as one
            Assert.Equal("Renamed: " + Lang.Name("Zıpkın"), Lang.T("Yeniden adlandırıldı: " + Lang.Name("Zıpkın")));
            Assert.Equal("Harpoon", Lang.T("Zıpkın"));
            Lang.UserName("Zıpkın");
            Assert.Equal("Zıpkın", Lang.T("Zıpkın"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void AYesNoChoiceReadsAsWords()
    {
        // [ui-anahtar] a setting's "true" and "false" are shown as words, the other choices as the pack has them
        Assert.Equal("Evet", Lang.ChoiceText("true"));
        Assert.Equal("Hayır", Lang.ChoiceText("False"));
        Lang.LoadJson("en", """{ "strings": { "Evet": "Yes", "Hayır": "No", "Kablo": "Cable" } }""");
        try
        {
            Assert.Equal(("Yes", "No", "Cable", "Cable"), (Lang.ChoiceText("true"), Lang.ChoiceText("false"), Lang.ChoiceText("Kablo"), Lang.ChoiceText("cable")));   // a code word through its Turkish
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void EveryPartsChoicesReadAsWords()
    {
        // [secenek-adi] an LED's colour stood as "red" in the Turkish inspector
        Lang.Load("tr");
        var choices = RobotTwin.CoreSim.Design.PartLibrary.Default.Parts.SelectMany(p => p.Parameters).Where(p => p.Choices != null).SelectMany(p => p.Choices!)
            .Distinct().Where(c => Regex.IsMatch(c, @"^\p{Ll}[\p{Ll}0-9 -]{2,}$")).ToList();
        Assert.True(choices.Count > 30, choices.Count.ToString());
        var raw = choices.Where(c => Lang.ChoiceText(c) == c).ToList();
        Assert.True(raw.Count == 0, "seçenek kod sözcüğüyle görünüyor: " + string.Join(", ", raw));
        try
        {
            Lang.Load("en");
            var turkish = choices.Where(c => Lang.ChoiceText(c).IndexOfAny("çğıöşüÇĞİÖŞÜ".ToCharArray()) >= 0).ToList();
            Assert.True(turkish.Count == 0, "İngilizcede Türkçe seçenek: " + string.Join(", ", turkish));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void AWordlessPatternIsIgnoredAndNothingLoops()
    {
        // "{…}" alone and "{…}: {…}" would match every text (the first one forever, its part being the text itself).
        Lang.LoadJson("en", """{ "strings": { "Hazır": "Ready" }, "patterns": { "{x}": "{0}", "{a}: {b}": "{0}: {1}", "Hız {v}": "Speed {0} {" } }""");
        try
        {
            Assert.Equal(1, Lang.Size.Patterns);   // only "Hız {v}" has words of its own
            Assert.Equal("Durum: Ready", Lang.T("Durum: Hazır"));   // not by the pattern: part by part
            Assert.Equal("Ready", Lang.T("Hazır"));
            Assert.Equal("Bir şey: başka", Lang.T("Bir şey: başka"));
            // A value with a stray brace leaves the text as it was.
            Assert.Equal("Hız 5", Lang.T("Hız 5"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void AMenusAccessKeyMovesToTheTranslationAndTheMostParticularPatternWins()
    {
        Lang.LoadJson("en", """{ "strings": { "Yardım": "Help" }, "patterns": { "{a} kΩ": "{0} kilo-ohm", "Direnç {a} kΩ": "Resistor {0} kΩ" } }""");
        try
        {
            Assert.Equal("_Help", Lang.T("_Yardım"));
            Assert.Equal("Resistor 22 kΩ", Lang.T("Direnç 22 kΩ"));
            Assert.Equal("4,7 kilo-ohm", Lang.T("4,7 kΩ"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void ASketchChangesOnlyWholeLinesAndSearchFindsBothLanguages()
    {
        Lang.LoadJson("de", """{ "strings": { "// Bardak dik bekler": "// The glass waits upright", "Direnç": "Resistor" }, "patterns": { "{a} ms bekle": "wait {0} ms" } }""");
        try
        {
            // Code: whole lines only, never a pattern (a pattern could reach into code).
            string sketch = "// Bardak dik bekler\r\ndelay(500); // 500 ms bekle\r\nvoid loop() {}";
            Assert.Equal("// The glass waits upright\r\ndelay(500); // 500 ms bekle\r\nvoid loop() {}", Lang.Code(sketch));
            // Search: the text as shown and as written, lower-cased.
            string hay = Lang.Searchable("Direnç 220 Ω");
            Assert.Contains(Lang.Fold("DİRENÇ"), hay);
            Lang.LoadJson("en", """{ "strings": { "Direnç": "Resistor" } }""");
            hay = Lang.Searchable("Direnç");
            Assert.Contains(Lang.Fold("RESISTOR"), hay);
            Assert.Contains("direnç", hay);
            // English folds "I" to "i" (Turkish would make it "ı").
            Assert.Equal("import", Lang.Fold("IMPORT"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void ATextJoinedFromPartsIsTranslatedPartByPart()
    {
        Lang.LoadJson("en", """{ "strings": { "Bantlı Konveyör": "Belted Conveyor", "sabit": "fixed", "Durum": "State", "Hazır": "Ready" } }""");
        try
        {
            Assert.Equal("Belted Conveyor · fixed", Lang.T("Bantlı Konveyör · sabit"));
            Assert.Equal("State: Ready", Lang.T("Durum: Hazır"));
            Assert.Equal("Belted Conveyor → O3:V+", Lang.T("Bantlı Konveyör → O3:V+"));
            // Nothing known: the text as it was; a time is not a "label: value".
            Assert.Equal("Bilinmeyen · metin", Lang.T("Bilinmeyen · metin"));
            // Two holes side by side: the first is the number ("%100" is not "1" and "00").
            Lang.LoadJson("en", """{ "patterns": { "(sertlik %{a}{b})": "(stiffness {0}%{1})", ", camsı geçiş {t} °C": ", glass transition {0} °C" } }""");
            Assert.Equal("(stiffness 100%, glass transition 60 °C)", Lang.T("(sertlik %100, camsı geçiş 60 °C)"));
            Assert.Equal("12:30", Lang.T("12:30"));
            // A readout's columns: the gap follows the number's width, the pattern takes any gap.
            Lang.LoadJson("en", """{ "strings": { "Gövde borusu (kraft)": "Body tube (kraft)" }, "patterns": { "Sol        {n} rpm ileri": "Left        {0} rpm forward" } }""");
            Assert.Equal("Left        59 rpm forward", Lang.T("Sol         59 rpm ileri"));
            Assert.Equal("Left        1205 rpm forward", Lang.T("Sol 1205 rpm ileri"));
            // An object named in English is found by its Turkish name.
            Assert.Equal("Gövde borusu (kraft)", Lang.Source("Body tube (kraft)"));
            // A trailing aside in brackets: the name and the aside each.
            Lang.LoadJson("en", """{ "strings": { "Bantlı Konveyör": "Belted Conveyor", "sabit": "fixed" } }""");
            Assert.Equal("Belted Conveyor (6)", Lang.T("Bantlı Konveyör (6)"));
            Assert.Equal("Belted Conveyor  (fixed)", Lang.T("Bantlı Konveyör  (sabit)"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void PartsThePackHasWordForWordWinOverAShortPatternAndOptionalEndingsAndNumbersAreKept()
    {
        Lang.LoadJson("en", """
        {
          "strings": { "İç direnç (0 = varsayılan)": "Internal resistance (0 = default)", "Duvar": "Wall", "Durum": "State", "Hazır": "Ready" },
          "patterns": {
            "İç {a}": "Inner {0}",
            "İtki    : {t} N · çıkış {v} m/s{choked}": "Thrust  : {0} N · exit {1} m/s{2}"
          }
        }
        """);
        try
        {
            // A label and its unit: the label is in the pack as it is, so "İç {…}" does not cut it ("Inner direnç …").
            Assert.Equal("Internal resistance (0 = default) (Ω)", Lang.T("İç direnç (0 = varsayılan) (Ω)"));
            Assert.Equal("State: Ready", Lang.T("Durum: Hazır"));
            // The pattern still does what it is for.
            Assert.Equal("Inner ring", Lang.T("İç ring"));
            // A hole at the very end may stay empty (an optional ending the code leaves out).
            Assert.Equal("Thrust  : 0.2 N · exit 21 m/s", Lang.T("İtki    : 0.2 N · çıkış 21 m/s"));
            // A numbered copy of a named thing.
            Assert.Equal("Wall 2", Lang.T("Duvar 2"));
            Assert.Equal("Wall 12", Lang.T("Duvar 12"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    [Fact]
    public void ALongRunOfLiveReadoutsLeavesTranslationsAsTheyWere()
    {
        // A readout drawn every frame asks for a new text each time (its value changes): after tens of thousands the
        // cache has turned over, and the interface's texts still translate, from the pack and from its patterns.
        Lang.LoadJson("en", """{ "strings": { "Ayarlar": "Settings" }, "patterns": { "Hız {v} m/s": "Speed {0} m/s" } }""");
        try
        {
            for (int i = 0; i < 25000; i++)
            {
                Assert.Equal($"Speed {i} m/s", Lang.T($"Hız {i} m/s"));
                if (i % 1000 == 0) Assert.Equal("Settings", Lang.T("Ayarlar"));
            }

            Assert.Equal("Speed 3 m/s", Lang.T("Hız 3 m/s"));
            // An English text the pack produced, seen again, is left as it is.
            Assert.Equal("Speed 24999 m/s", Lang.T("Speed 24999 m/s"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    /// <summary>Texts English runs of every world and circuit showed Turkish, with the built-in pack.</summary>
    [Theory]
    [InlineData("Prob: OUTPUT", "Probe: OUTPUT")]
    [InlineData("Hatalar · 3", "Errors · 3")]
    [InlineData("Q1.D ↔ VBAT: 0 mm (en az 0.2 mm) · Üst bakır", "Q1.D ↔ VBAT: 0 mm (min 0.2 mm) · Top copper")]
    [InlineData("DRC kuralı 'Kısa devre': Uyarı", "DRC rule 'Short circuit': Warning")]
    [InlineData("2 hata, 1 uyarı, 1 istisna", "2 errors, 1 warnings, 1 exclusions")]
    [InlineData("0 hata · 2 uyarı · 0 bilgi · t = 0 s", "0 errors · 2 warnings · 0 info · t = 0 s")]
    [InlineData("İç direnç (Ω)", "Internal resistance (Ω)")]
    [InlineData("Duvar 2", "Wall 2")]
    [InlineData("İtki    : 0.2 N · 8.4 g/s · çıkış 21 m/s", "Thrust  : 0.2 N · 8.4 g/s · exit 21 m/s")]
    [InlineData("12k nokta", "12k points")]
    [InlineData("Doluluk 40.0 %", "Duty 40.0 %")]
    [InlineData("takılmaz: D1 · değer: R1", "not fitted: D1 · value: R1")]
    [InlineData("Zaman adımı: ilk 2 s yarım adımla (250 µs) yeniden: konum en çok 0.123 mm farklı (BT1) — adımdan bağımsız sayılır",
        "Time step: the first 2 s again at half the step (250 µs): positions differ by at most 0.123 mm (BT1) — independent of the step")]
    [InlineData("Sıcaklığı dünyanın ısı hesabından: ısı sığası 9 J/K, h = 39 W/m²K (akıştan 39), ortam 25 °C.",
        "Its temperature from the world's own heat: heat capacity 9 J/K, h = 39 W/m²K (39 from the flow), ambient 25 °C.")]
    [InlineData("40×30 hücre (2×2 mm), bakırıyla iletkenliği 0.3–8.8 W/m·K, ortalaması kartın dünyadaki sıcaklığı, ortam 25 °C.",
        "40×30 cells (2×2 mm), conducting 0.3 to 8.8 W/m·K by its copper, its mean the board's temperature in the world, ambient 25 °C.")]
    [InlineData("1S LiPo · ısı gücü", "1S LiPo · heat")]
    [InlineData("Ağ bu parça için seçildi: en zorlanan yerde yarı boy elemanla en büyük gerilme %3.4 değişiyor.",
        "The mesh was chosen for this part: with elements half as long where it works hardest, the largest stress changes by 3.4%.")]
    [InlineData("En büyük gerilme ağla yakınsamıyor: en zorlanan yerde yarı boy elemanla %27 değişiyor (keskin bir iç köşede ağ inceldikçe büyür).",
        "The largest stress does not settle with the mesh: with elements half as long where the part works hardest it changes by 27% (at a sharp inside corner it grows as the mesh gets finer).")]
    [InlineData("Ağ (Braket): daha ince ağda gerilme %27 değişiyor (ağla yakınsamıyor)",
        "Mesh (Braket): the stress changes by 27% on a finer mesh (does not settle with the mesh)")]
    [InlineData("Ağ (Gövde): daha ince ağda gerilme %12.5 değişiyor (ağa duyarlı)", "Mesh (Body): the stress changes by 12.5% on a finer mesh (depends on the mesh)")]
    [InlineData("Ağ (Gövde): daha ince ağda gerilme %0.5 değişiyor (ağdan bağımsız)", "Mesh (Body): the stress changes by 0.5% on a finer mesh (independent of the mesh)")]
    [InlineData("Zaman adımı: 100 µs seçildi, 250 µs ile karşılaştırıldı · konum farkı 1.15 mm · en büyük yük farkı %10.8 (Kol 2) — adımla yakınsamıyor",
        "Time step: 100 µs chosen, held against 250 µs · position difference 1.15 mm · largest load difference 10.8% (Arm 2) — does not settle with the step")]
    [InlineData("R1: Hafif alternatifinde değer 1k", "R1: value 1k in the Hafif alternative")]
    [InlineData("Alternatif silindi: Hafif (geri alınabilir)", "Alternative deleted: Hafif (can be undone)")]
    [InlineData("R1 → R7: adı değişecek, yeri ve izleri korunur", "R1 → R7: will be renamed, keeping its place and tracks")]
    [InlineData("1 parçanın adı değişecek, yeri korunur (R1 → R7)", "1 part will be renamed, keeping its place (R1 → R7)")]
    [InlineData("U2 devrede yok, kaldırılacak", "U2 is no longer in the circuit and will be removed")]
    [InlineData("1 parça kaldırılacak", "1 part will be removed")]
    [InlineData("3 parça eklenecek", "3 parts will be added")]
    [InlineData("Şema, PCB ve montaj arasında 2 tutarsızlık var.", "2 things are out of step between the schematic, the PCB and the assembly.")]
    [InlineData("RW-7: şema, PCB ve montaj arasında 1 tutarsızlık var.", "RW-7: 1 thing is out of step between the schematic, the PCB and the assembly.")]
    [InlineData("Montajın izlediği proje dosyası bulunamadı: D:\\p\\a.rwproj", "The project file this assembly follows was not found: D:\\p\\a.rwproj")]
    [InlineData("Şema değişti. Kartı güncellemek şunları yapacak:\n1 parça kalkacak (R2)", "The schematic changed. Updating the board will make these changes:\n1 part will be removed (R2)")]
    [InlineData("Gövde sıcaklığı: 25.0 °C · Asetal (POM): katı (sertlik %100)", "Body temp      : 25.0 °C · Acetal (POM): solid (stiffness 100%)")]
    [InlineData("Dişli z20 ile Dişli z40 kavrıyor: 20:40, eksen mesafesi 30 mm.", "Gear z20 and Gear z40 mesh: 20:40, 30 mm between their axes.")]
    [InlineData("Mil Ø8, KP08 içinde döner (Bilyalı rulman (608)).", "Shaft Ø8 turns in KP08 (Ball bearing (608)).")]
    [InlineData("Mekanizma kuruldu: 13 bağlantı, 2 dişli / vida bağı", "Mechanism built: 13 joints, 2 gear / screw couplings")]
    [InlineData("Uzunluk (L1)", "Length (L1)")]
    [InlineData("Çizgi geri alındı, kısıtlar çelişiyor: Uzunluk (L1) · Dikey (L2)", "Line undone, the constraints contradict each other: Length (L1) · Vertical (L2)")]
    [InlineData("Başka kısıtları tekrarlıyor: Paralel (L1–L3)", "Repeats other constraints: Parallel (L1–L3)")]
    [InlineData("3 serbestlik kaldı.", "3 degrees of freedom left.")]
    [InlineData("4 çizgi, 2 daire, 1 yay · 15 kısıt", "4 lines, 2 circles, 1 arcs · 15 constraints")]
    [InlineData("ızgara 5 mm", "grid 5 mm")]
    [InlineData("Yatay ölçü (P1–P6)", "Horizontal dimension (P1–P6)")]
    [InlineData("1456 mm²: destek gerekir (45°'den yatık)", "1456 mm²: needs support (flatter than 45°)")]
    [InlineData("Üst yüz tablaya konursa sarkma 0 mm² olur.", "With the top face on the bed the overhang is 0 mm².")]
    [InlineData("10,1 g · 3,39 m · 38 dk · 143 katman", "10,1 g · 3,39 m · 38 min · 143 layers")]
    [InlineData("en ince 0,6 mm: 0,9 mm'den ince 1800 mm²", "thinnest 0,6 mm: 1800 mm² thinner than 0,9 mm")]
    [InlineData("sığmaz (300 × 20 × 20 mm)", "does not fit (300 × 20 × 20 mm)")]
    [InlineData("Eş eksenli: 2 serbestlik kaldı", "Concentric: 2 degrees of freedom left")]
    [InlineData("Bağlar (2)", "Mates (2)")]
    [InlineData("başka bağları tekrarlıyor: Yüz yüze (Masa – Blok)", "repeats other mates: Face to face (Masa – Blok)")]
    [InlineData("Bağlardan eklem kur (menteşe)", "Build the joint from the mates (hinge)")]
    [InlineData("Mesafe: şimdiki 12,5 mm", "Distance: now 12,5 mm")]
    [InlineData("Yüz yüze eklenmedi: öteki bağlarla çelişiyor", "Face to face was not added: contradicts the other mates")]
    [InlineData("Formül kurulmadı: 'genislik' tanımlı değil", "Formula not set: 'genislik' is not defined")]
    [InlineData("Parametre: a: döngü: a → b → a", "Parameter: a: loop: a → b → a")]
    [InlineData("Uzunluk (L1): formül kaldırıldı", "Length (L1): formula removed")]
    [InlineData("Modelin sınırları (2)", "The model's limits (2)")]
    [InlineData("ısıl kapanma: 151 °C (2.4 W kayıp)", "thermal shutdown: 151 °C (2.4 W lost)")]
    [InlineData("Sensör kaydı yazıldı: 3 CSV, 1240 satır", "Sensor log written: 3 CSV files, 1240 rows")]
    [InlineData("çip 28.0 °C", "chip 28.0 °C")]
    [InlineData("Duruş füzyonu karşılaştırması", "Compare attitude fusion")]
    [InlineData("Yalnız jiroskop", "Gyro alone")]
    [InlineData("12 / 30 koşu", "12 / 30 runs")]
    [InlineData("1.234.567 çevrim · t = 0,012345 s", "1.234.567 cycles · t = 0,012345 s")]
    [InlineData("56,6 Hz · yüksek 1,03 ms", "56,6 Hz · high 1,03 ms")]
    [InlineData("97× · en uzun 5,9 µs", "97× · longest 5,9 µs")]
    [InlineData("14 kenar", "14 edges")]
    [InlineData("OPC UA     : opc.tcp://127.0.0.1:4840 · 12 değişken", "OPC UA     : opc.tcp://127.0.0.1:4840 · 12 variables")]
    [InlineData("10 kart: toplam 17,70 USD · kart başına 1,77 USD", "10 boards: total 17,70 USD · 1,77 USD a board")]
    [InlineData("R1 taşındı: (17.29, 25.36) → (22.29, 25.36) mm", "R1 moved: (17.29, 25.36) → (22.29, 25.36) mm")]
    [InlineData("GND: 23 yol 54.6 mm, 0 via → 22 yol 49.9 mm, 0 via", "GND: 23 tracks 54.6 mm, 0 vias → 22 tracks 49.9 mm, 0 vias")]
    [InlineData("Besleme    : 6,00 bar · KMP1 tankından · çift bobinli valf", "Supply     : 6,00 bar · from KMP1's tank · double-solenoid valve")]
    [InlineData("Motor      : ÇALIŞIYOR · %78", "Motor      : RUNNING · 78%")]
    [InlineData("Yanıt      : 6 · CRC hatası 1 · bozuk karakter 0", "Answered   : 6 · CRC errors 1 · broken characters 0")]
    [InlineData("Q1 kapağa 0,6 mm giriyor (gövdesi 15 mm, kartın üstünde 14,4 mm var)", "Q1 goes 0,6 mm into the lid (its body is 15 mm, there are 14,4 mm above the board)")]
    [InlineData("J1 sağ duvara 2,0 mm giriyor", "J1 goes 2,0 mm into the right wall")]
    [InlineData("51 × 36 × 21 mm iç · ayaklar 5 mm · 1 açıklık", "51 × 36 × 21 mm inside · standoffs 5 mm · 1 openings")]
    [InlineData("9 Gerber ve 2 delik dosyası kartla aynı (bağımsız okuyucuyla, 20 µm çözünürlükte)", "9 Gerber and 2 drill files match the board (read by an independent reader, at 20 µm)")]
    [InlineData("delik eksik: Ø0.8 mm (12.5, 30.1)", "hole missing: Ø0.8 mm (12.5, 30.1)")]
    [InlineData("PWM 490 Hz · %50 (şimdi)", "PWM 490 Hz · 50% (now)")]
    [InlineData("Pencere 20,0 ms · sağ kenar t = 0,035647 s · tekerlek yakınlaştırır, sürükleme geri kaydırır, çift tık şimdiye döner", "Window 20,0 ms · right edge t = 0,035647 s · the wheel zooms, dragging scrolls back, a double click returns to now")]
    [InlineData("Sapma  0.620 mm · yükten 0.451 mm", "Sag    0.620 mm · load 0.451 mm")]
    [InlineData("DFM · Asit tuzağı", "DFM · Acid trap")]
    [InlineData("D+ / D-: 33 / 30 mm, fark 3 mm (en çok 1.25 mm); kısa olanı menderesle uzatın", "D+ / D-: 33 / 30 mm, difference 3 mm (at most 1.25 mm); lengthen the shorter one with a meander")]
    [InlineData("33 / 30 mm · fark 3 mm · %91 yan yana", "33 / 30 mm · difference 3 mm · 91% side by side")]
    [InlineData("N1 yolları 45° ile birleşiyor: 90°'den dar köşede aşındırma sıvısı kalır, bakır incelir", "N1 tracks meet at 45°: in a corner sharper than 90° the etchant stays and thins the copper")]
    [InlineData("Test kapsamı %75 (3/4 hat)", "Test coverage 75% (3/4 nets)")]
    [InlineData("Not: bu kart en son arduino-cli 1.5.0 · arduino:avr 1.8.6 ile derlenmişti; bu derleme arduino-cli 1.6.0 · arduino:avr 1.8.8 ile.", "Note: this board was last built with arduino-cli 1.5.0 · arduino:avr 1.8.6; this build is with arduino-cli 1.6.0 · arduino:avr 1.8.8.")]
    [InlineData("Dünyada 'Araba' adında bir nesne yok.", "There is no object called 'Car' in the world.")]
    [InlineData("Yolda çarpışma: L2 ↔ O4:box1, hareketin 0.42 s'sinde (31 mm iç içe)", "Collision on the path: L2 ↔ O4:box1, 0.42 s into the move (31 mm overlap)")]
    [InlineData("VCC 4.20 V'a düştü, çalışma sınırının altında (en az 4.50 V)", "VCC fell to 4.20 V, below its operating limit (at least 4.50 V)")]
    [InlineData("V+ 4.79 V'a düştü, çalışma sınırının altında (en az 4.80 V); son uyarıdan beri 11 kez daha düşmüştü", "V+ fell to 4.79 V, below its operating limit (at least 4.80 V); it had fallen 11 more times since the last warning")]
    [InlineData("V+ toparlandı; 12 ms sınırın altında kaldı, en düşük 4.61 V", "V+ recovered; 12 ms below its limit, lowest 4.61 V")]
    [InlineData("V+ 6.40 V, en çok 6.00 V olmalı", "V+ 6.40 V, should be at most 6.00 V")]
    [InlineData("Adım sırası: ilk 1 s mekanik önce yeniden: konum en çok 0.422 mm farklı (R1) — sıradan bağımsız sayılır · konumda sıranın etkisi adımınkinin %22 kadarı", "Step order: the first 1 s again with the mechanics first: positions differ by at most 0.422 mm (R1) — independent of the order · on the paths the order's effect is 22% of the step's")]
    [InlineData("1. GY-521 MPU-6050 Modülü (VCC): 1.00 ms'de çalışma aralığında, 3.20–3.20 V gördü", "1. GY-521 MPU-6050 Module (VCC): within its operating range at 1.00 ms, saw 3.20–3.20 V")]
    [InlineData("HC-SR04 Ultrasonik Sensör: VCC hiç 4.50 V'a çıkmadı (en çok 3.209 V): veri sayfasındaki çalışma aralığının altında", "HC-SR04 Ultrasonic Sensor: VCC never reached 4.50 V (at most 3.209 V): below its datasheet operating range")]
    [InlineData("SG90 Mikro Servo: V+ 9.59 V'u gördü, en çok 6.00 V olmalı", "SG90 Micro Servo: V+ saw 9.59 V, should be at most 6.00 V")]
    [InlineData("bellek: çizim 300 KB tutuyor (yığın 260 KB, görev yığınları 40 KB); gerçek bir ESP32'de yaklaşık 289 KB boş yığın var, orada bellek biterdi (malloc NULL döner, new çöker)", "memory: the sketch holds 300 KB (heap 260 KB, task stacks 40 KB); a real ESP32 has about 289 KB of free heap, so it would run out there (malloc returns NULL, new crashes)")]
    [InlineData("bellek: çizim 250 KB tutuyor; bu, gerçek bir ESP32'deki boş yığının (~289 KB) yüzde 86 kadarı, kart üzerinde az yer kaldı", "memory: the sketch holds 250 KB, 86 % of a real ESP32's free heap (~289 KB); little room is left on the board")]
    [InlineData("D1: veri 3.3 V, 5.0 V'luk şeridin VIH sınırının (3.5 V) altında: çoğu şeritte çalışır ama güvencesi yok; seviye dönüştürücü (74AHCT125) ya da ilk LED'i bir diyotla ~4,3 V'tan besleme", "D1: data at 3.3 V is below a 5.0 V strip's VIH (3.5 V): it works on most strips but is not guaranteed; use a level shifter (74AHCT125) or feed the first LED from ~4.3 V through a diode")]
    [InlineData("LED şeridi U1 D6 hattına bağlandı (8 LED)", "LED strip connected to U1 D6 (8 LEDs)")]
    [InlineData("1240 satır, 3 sensör: C:\\Belgeler\\RobotWin\\Robot-20261126-101500", "1240 rows, 3 sensors: C:\\Belgeler\\RobotWin\\Robot-20261126-101500")]
    [InlineData("U3 akımını izle", "Watch U3 current")]
    [InlineData("M1 akımı osiloskopta; simülasyonu başlatın (F5)", "M1 current is on the oscilloscope; start the simulation (F5)")]
    [InlineData("Kurulu SDK'lar: 11.0.100. Betikler bu uygulamanın çalışma zamanına (.NET 10) göre derlenmeli; bunun için bir .NET 10.x SDK gerekir (indirme yapılmaz).", "Installed SDKs: 11.0.100. Scripts must be compiled against this app's runtime (.NET 10), which needs a .NET 10.x SDK (nothing is downloaded).")]
    [InlineData("Hafif kurulum · .NET 10 Masaüstü Çalışma Zamanı ile", "Lite installation · with the .NET 10 Desktop Runtime")]
    [InlineData("(simülatör: çizimin süreci beklenmedik biçimde kapandı: yığın taştı (0xC00000FD))", "(simulator: the sketch's process ended unexpectedly: stack overflow (0xC00000FD))")]
    [InlineData("çizim kendi sürecinde çalışıyor (korumalı alan kurulamadı: korumalı alanda (AppContainer) süreç başlatılamadı (Win32 hata kodu 5))", "the sketch runs in its own process (the sandbox could not be set up: the process could not start in the sandbox (AppContainer) (Win32 error 5))")]
    [InlineData("OPC UA dinleniyor: opc.tcp://127.0.0.1:4840 (Hat1), Basic256Sha256 imza ve şifre", "OPC UA listening: opc.tcp://127.0.0.1:4840 (Hat1), Basic256Sha256 signed and encrypted")]
    [InlineData("OPC UA: 'SCADA' kullanıcısı reddedildi (adı ya da parolası yanlış)", "OPC UA: user 'SCADA' was refused (wrong name or password)")]
    // the world's interference check and a library's part-ID conflicts are two things, each with its singular
    [InlineData("3 çakışma", "3 interferences")]
    [InlineData("1 çakışma", "1 interference")]
    [InlineData("2 kimlik çakışması", "2 ID conflicts")]
    [InlineData("1 kimlik çakışması", "1 ID conflict")]
    [InlineData("1 hata · 2 uyarı · 1 satır", "1 error · 2 warnings · 1 line")]
    [InlineData("4 kütüphane · 120 parça · 1 kapalı · 1 kimlik çakışması · D:\\Kütüphaneler", "Libraries: 4 · parts: 120 · disabled: 1 · ID conflicts: 1 · D:\\Kütüphaneler")]
    public void TextsRunsLeftTurkishAreEnglish(string turkish, string english)
    {
        Lang.Load("en");
        try
        {
            Assert.Equal(english, Lang.T(turkish));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    /// <summary>
    /// Every Turkish label written in the Studio's XAML has its English in the built-in pack, so a label added
    /// without one fails here instead of showing Turkish in the English interface.
    /// </summary>
    /// <summary>
    /// [ui-etiket] A field's label is its name and unit: what an empty or zero value does ("Kütle (g, 0 = otomatik)",
    /// "Patlama basıncı (bar, boş = malzemeden)") is the guide's, not the panel's. New fields kept bringing them back.
    /// </summary>
    [Fact]
    public void NoLabelExplainsItsEmptyOrZeroValue()
    {
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        // a quoted text with a parenthesis that says what empty or 0 means
        var explained = new Regex("\"[^\"\\n]*\\([^\")\\n]*(?:\\bboş\\s*[=:]|\\bboşsa\\b|\\b0\\s*[=:]\\s*[^\\d\\s,.)]|\\b360\\s*=|\\b1\\s*=\\s*kırılma)[^\")\\n]*\\)[^\"\\n]*\"");
        var found = new System.Collections.Generic.List<string>();
        foreach (var root in new[] { System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio"), System.IO.Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Design"), System.IO.Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Sdk") })
            foreach (var f in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                if (f.Contains("\\obj\\") || f.Contains("\\bin\\") || f.Contains("/obj/") || f.Contains("/bin/")) continue;
                foreach (var line in System.IO.File.ReadLines(f))
                {
                    string code = line.TrimStart();
                    if (code.StartsWith("//") || code.StartsWith("///")) continue;
                    foreach (Match m in explained.Matches(line)) found.Add(System.IO.Path.GetFileName(f) + ": " + m.Value);
                }
            }

        Assert.True(found.Count == 0, "Labels that explain an empty or zero value:\n" + string.Join("\n", found.Take(40)));
    }

    /// <summary>
    /// [ui-aciklama-kalinti] A tool's hint line is its name and values, not how to use it: "Kablo: bir pine tıklayın … · Esc:
    /// iptal" kept coming back in mouse rows and status lines. A text telling the user to click, drag, pick or press, or
    /// carrying "Esc: …", turns this red.
    /// </summary>
    [Fact]
    public void NoHintTellsHowToUseATool()
    {
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var howTo = new Regex("\"[^\"\\n]*(?:\\b(?:tıklayın|sürükleyin|seçin|basın|bırakın|çizin|yazın)\\b[^\"\\n]*·|·\\s*Esc\\s*:)[^\"\\n]*\"");
        var found = new System.Collections.Generic.List<string>();
        foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio"), "*.cs", System.IO.SearchOption.AllDirectories))
        {
            if (f.Contains("\\obj\\") || f.Contains("\\bin\\") || f.Contains("/obj/") || f.Contains("/bin/")) continue;
            foreach (var line in System.IO.File.ReadLines(f))
            {
                if (line.TrimStart().StartsWith("//")) continue;
                foreach (Match m in howTo.Matches(line)) found.Add(System.IO.Path.GetFileName(f) + ": " + m.Value);
            }
        }

        Assert.True(found.Count == 0, "Hints that tell how to use a tool:\n" + string.Join("\n", found.Take(40)));
    }

    [Fact]
    public void EveryXamlLabelHasItsEnglish()
    {
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var turkish = new Regex("[çğıöşüÇĞİÖŞÜ]");
        var attr = new Regex("\\b(Text|Content|Header|ToolTip|Title)=\"([^\"{][^\"]*)\"");
        Lang.Load("en");
        try
        {
            var missing = new System.Collections.Generic.List<string>();
            foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio"), "*.xaml", System.IO.SearchOption.AllDirectories))
            {
                if (f.Contains("\\obj\\") || f.Contains("\\bin\\")) continue;
                foreach (Match m in attr.Matches(System.IO.File.ReadAllText(f)))
                {
                    string text = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value).Replace("&#x0a;", "\n");
                    if (turkish.IsMatch(text) && Lang.T(text) == text) missing.Add(System.IO.Path.GetFileName(f) + ": " + text);
                }
            }

            Assert.True(missing.Count == 0, "XAML labels with no English:\n" + string.Join("\n", missing.Take(40)));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    /// <summary>[yuk-kayit] What a recording's channels and their groups are called is in the pack: the render's charts list them.</summary>
    [Fact]
    public void EveryChannelOfARecordingHasItsEnglish()
    {
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var names = new System.Collections.Generic.SortedSet<string>(System.StringComparer.Ordinal);
        foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.Combine(dir!, "CoreSim", "src", "RobotTwin.CoreSim", "Analysis"), "*.cs", System.IO.SearchOption.AllDirectories))
        {
            string code = System.IO.File.ReadAllText(f);
            foreach (Match by in Regex.Matches(code, "\\bChannel (\\w+)\\(string key, string label, string unit\\) =>"))
                foreach (Match m in Regex.Matches(code, "\\b" + by.Groups[1].Value + "\\(\"[^\"]*\", \"([^\"]+)\"")) names.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(code, "\\.Get\\(\"[^;]*?\"([^\";]*)\", \"([^\"]*)\", \"([^\"]+)\"\\)"))
            {
                names.Add(m.Groups[1].Value.Split(" · ")[^1].Trim());
                foreach (var g in m.Groups[3].Value.Split('/')) names.Add(g);
            }

            foreach (Match m in Regex.Matches(code, "\\bg = \"([^\"]+)/\" \\+")) foreach (var g in m.Groups[1].Value.Split('/')) names.Add(g);
        }

        Assert.True(names.Count > 100, "found only " + names.Count);
        using var pack = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio", "Lang", "en.json")));
        var known = pack.RootElement.GetProperty("strings");
        var missing = names.Where(n => n.Count(char.IsLetter) > 2 && !known.TryGetProperty(n, out _)).ToList();
        Assert.True(missing.Count == 0, "Channels with no English:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void ATurkishPercentReadsTheLanguagesWay()
    {
        // the render's "Gerilme: Üst plaka · %100" read "%100" in English: a name in the text, so no pattern took it
        Lang.Load("en");
        try
        {
            Assert.EndsWith("· 100%", Lang.T("Gerilme: Kol (arka sol) · %100"));
            Assert.Contains("±5%", Lang.T("Akım 2 A ±%5"));
            Assert.Equal("100%", Lang.Percent(100, "0"));
            Assert.Equal("printf(\"%d\")", Lang.LocalPercents("printf(\"%d\")"));   // not a number after it: left alone
            Assert.Equal("a%5", Lang.LocalPercents("a%5"));   // inside a word: left alone
        }
        finally
        {
            Lang.Load("tr");
        }

        Assert.Equal("%100", Lang.T("%100"));
    }

    [Fact]
    public void ThePackHasEveryKeyOnce()
    {
        // [lang] a key written twice reads as the last one only: the pack must say each text once
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var bytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio", "Lang", "en.json"));
        var reader = new System.Text.Json.Utf8JsonReader(bytes, new System.Text.Json.JsonReaderOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
        var seen = new System.Collections.Generic.Stack<System.Collections.Generic.HashSet<string>>();
        var twice = new System.Collections.Generic.List<string>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case System.Text.Json.JsonTokenType.StartObject:
                    seen.Push(new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal));
                    break;
                case System.Text.Json.JsonTokenType.EndObject:
                    seen.Pop();
                    break;
                case System.Text.Json.JsonTokenType.PropertyName:
                    string key = reader.GetString()!;
                    if (!seen.Peek().Add(key)) twice.Add(key);
                    break;
            }
        }

        Assert.True(twice.Count == 0, "Keys written twice in en.json:\n" + string.Join("\n", twice.Take(40)));
    }

    [Fact]
    public void APatternsValueNamesItsHolesByNumber()
    {
        // [lang] a pattern's value takes the key's holes as {0}, {1} … (string.Format): a value written with "{…}" made
        // the format throw and the text stayed Turkish ("en çok değişen: …", "konum farkı … mm" in the render's Accuracy tab)
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio", "Lang", "en.json")));
        var bad = new System.Collections.Generic.List<string>();
        foreach (var p in doc.RootElement.GetProperty("patterns").EnumerateObject())
        {
            string value = p.Value.GetString() ?? string.Empty;
            int holes = Regex.Matches(p.Name, @"\{[^{}]*\}").Count;   // every {…} of the key is a hole, as Lang reads it
            int k = 0;
            if (Regex.Replace(p.Name, @"\{[^{}]*\}", _ => "{" + k++ + "}") == value) continue;   // the same text: Lang leaves it out too
            if (value.Contains("{}")) continue;   // a sketch's code ("void loop() {}"): kept as it is, nothing to translate
            var used = Regex.Matches(value, @"\{(\d+)[^}]*\}").Select(m => int.Parse(m.Groups[1].Value)).ToList();
            if (value.Contains("{…}") || used.Any(n => n >= holes)) bad.Add(p.Name + " → " + value);
            else
            {
                try
                {
                    _ = string.Format(System.Globalization.CultureInfo.InvariantCulture, value, Enumerable.Range(0, holes).Select(i => (object)"x").ToArray());
                }
                catch (System.FormatException)
                {
                    bad.Add(p.Name + " → " + value);
                }
            }
        }

        Assert.True(bad.Count == 0, "Pattern values that cannot take their holes:\n" + string.Join("\n", bad.Take(40)));
    }

    [Fact]
    public void EveryKeyIsInTheSectionThatCanMatchIt()
    {
        // [lang] "strings" are looked up whole, so a pattern's "{…}" there never matches (a format string's "{0:G3}" does:
        // the code translates the format before filling it); a "patterns" key without a hole is dropped as a pattern:
        // either way its translation never shows
        string? dir = System.AppContext.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Studio", "RobotWin.Studio"))) dir = System.IO.Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir!, "Studio", "RobotWin.Studio", "Lang", "en.json")));
        var holed = doc.RootElement.GetProperty("strings").EnumerateObject().Select(p => p.Name).Where(k => k.Contains("{…}", System.StringComparison.Ordinal)).ToList();
        var whole = doc.RootElement.GetProperty("patterns").EnumerateObject().Select(p => p.Name).Where(k => !Regex.IsMatch(k, @"\{[^{}]*\}")).ToList();
        Assert.True(holed.Count == 0, "Keys with a hole among the exact strings (move them to patterns):\n" + string.Join("\n", holed.Take(40)));
        Assert.True(whole.Count == 0, "Keys without a hole among the patterns (move them to strings):\n" + string.Join("\n", whole.Take(40)));
    }

    [Fact]
    public void TurkishTranslatesNothing()
    {
        Lang.Load("tr");
        Assert.Equal("Ayarlar", Lang.T("Ayarlar"));
        Assert.False(Lang.Active);
    }

    [Fact]
    public void TheEnglishPackIsWholeAndItsPatternsHaveTheirParts()
    {
        Assert.Contains(Lang.Available(), l => l.Id == "en");
        Lang.Load("en");
        try
        {
            var (exact, patterns) = Lang.Size;
            Assert.True(exact > 1000, $"{exact} texts");
            Assert.True(patterns > 100, $"{patterns} patterns");
            Assert.Equal("Settings", Lang.T("Ayarlar"));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    /// <summary>[ad-butun] An object's name is read whole or left as written; a readout's column takes one space only before a number.</summary>
    [Fact]
    public void AnObjectsNameIsReadWholeOrLeftAsWritten()
    {
        Lang.LoadJson("en", """{ "strings": { "Taban": "Base", "Duvar": "Wall", "Kepçe": "Ladle" }, "patterns": { "Sol         {n}": "Left        {0}", "Kol {n}": "Arm {0}", "{a} dünyaya eklendi": "{0} added to the world" } }""");
        try
        {
            // a lamp the user named: no readout's column reads its first word (it stood as "Left        sinyal arka")
            Assert.Equal("Sol sinyal arka", Lang.T("Sol sinyal arka"));
            Assert.Equal("Sol sinyal arka added to the world", Lang.T("Sol sinyal arka dünyaya eklendi"));
            // the readout itself, at any width of its number
            Assert.Equal("Left        205", Lang.T("Sol        205"));
            Assert.Equal("Left        12345", Lang.T("Sol 12345"));
            Assert.Equal("Left        -7", Lang.T("Sol -7"));
            // where a list shows a name: whole by the pack or as written, and marked
            Assert.Equal(Lang.Name("Base"), Lang.ObjectName("Taban"));
            Assert.Equal(Lang.Name("Wall 2"), Lang.ObjectName("Duvar 2"));
            Assert.Equal(Lang.Name("Arm 1"), Lang.ObjectName("Kol 1"));
            Assert.Equal(Lang.Name("Kol kapak"), Lang.ObjectName("Kol kapak"));   // a pattern's hole takes no words of a name
            Assert.Equal(Lang.Name("Sol sinyal arka"), Lang.ObjectName("Sol sinyal arka"));
            Assert.Equal("Base V+ → Sol sinyal arka A", Lang.NameText("Taban") + " V+ → " + Lang.NameText("Sol sinyal arka") + " A");
            // marked once, and left alone where it is shown
            Assert.Equal(Lang.ObjectName("Taban"), Lang.Name(Lang.ObjectName("Taban")));
            Assert.Equal(Lang.ObjectName("Taban"), Lang.T(Lang.ObjectName("Taban")));
            Assert.Equal("Sol sinyal arka: " + Lang.ObjectName("Taban"), Lang.T("Sol sinyal arka: " + Lang.ObjectName("Taban")));
            // a name the user gave stays as written
            Assert.Equal(Lang.Name("Ladle"), Lang.ObjectName("Kepçe"));
            Lang.UserName("Kepçe");
            Assert.Equal(Lang.Name("Kepçe"), Lang.ObjectName("Kepçe"));
            Assert.Equal(string.Empty, Lang.NameText(null));
        }
        finally
        {
            Lang.Load("tr");
        }
    }

    /// <summary>[ad-butun] The built-in worlds' objects are called in a list what they are called elsewhere: reading a name whole loses none of them.</summary>
    [Fact]
    public void EveryTemplatesObjectIsNamedInAListAsElsewhere()
    {
        Lang.Load("en");
        try
        {
            var lib = RobotTwin.CoreSim.Design.PartLibrary.Default;
            var differ = new System.Collections.Generic.List<string>();
            int seen = 0;
            foreach (var world in RobotTwin.CoreSim.Sandbox.WorldCatalog.Names)
            {
                var w = RobotTwin.CoreSim.Sandbox.WorldCatalog.Build(world, lib)!;
                var names = w.Objects.Select(o => o.Name).Concat((w.Ropes ?? new System.Collections.Generic.List<RobotTwin.CoreSim.Sandbox.WorldRope>()).Select(r => r.Name));
                foreach (var n in names.Where(n => !string.IsNullOrEmpty(n)).Distinct())
                {
                    seen++;
                    if (Lang.NameText(n) != Lang.T(n)) differ.Add($"{world}: \"{n}\" in a list \"{Lang.NameText(n)}\", elsewhere \"{Lang.T(n)}\"");
                }
            }

            Assert.True(seen > 200, $"{seen} names");
            Assert.True(differ.Count == 0, $"{differ.Count} of {seen} names differ:\n" + string.Join("\n", differ.Take(60)));
        }
        finally
        {
            Lang.Load("tr");
        }
    }
}
