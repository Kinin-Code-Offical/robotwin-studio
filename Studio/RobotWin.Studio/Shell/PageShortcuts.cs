namespace RobotWin.Studio.Shell
{
    /// <summary>
    /// [keys] The keys of the schematic and PCB editors, rebindable in Ayarlar → Klavye kısayolları. Each page keeps its
    /// default keys in its own key handler; <see cref="Shortcuts.Translate"/> turns a chosen key into the default one
    /// before the page sees it, so a tool moves to another key without the page knowing. Single letters are fine here:
    /// a page's keys only work while its canvas has the focus, not while typing in a box.
    /// </summary>
    internal static class PageShortcuts
    {
        public const string Schematic = "devre";
        public const string Pcb = "pcb";
        public const string World = "dunya";
        public const string Code = "kod";
        public const string Model = "parca";

        /// <summary>[tus-ipucu] The keys' page for one of the window's pages ("schematic" → "devre"); null for a page without its own.</summary>
        public static string? Of(string? page) => page switch
        {
            "schematic" => Schematic, "pcb" => Pcb, "world" or "assembly" => World, "code" => Code, "model" => Model, _ => null,
        };

        public static void RegisterAll()
        {
            void S(string id, string title, string keys) => Shortcuts.RegisterPage(Schematic, "devre." + id, "Devre sayfası", title, keys);
            S("parca", "Parça ekle", "A");
            S("guc", "Güç sembolü ekle", "P");
            S("kablo", "Kablo çiz", "W");
            S("etiket", "Hat etiketi", "L");
            S("nc", "Bağlantısız (NC) işareti", "Q");
            S("metin", "Metin ekle", "T");   // [notes]
            S("tasi", "Taşı", "M");
            S("surukle", "Kablolarıyla sürükle", "G");
            S("dondur", "Döndür", "R");
            S("aynala-x", "Yatay aynala", "X");
            S("aynala-y", "Dikey aynala", "Y");
            S("ozellik", "Özellikler", "E");
            S("deger", "Değeri düzenle", "V");
            S("datasheet", "Veri sayfası", "D");
            S("cogalt", "Çoğalt", "C");
            S("sil", "Sil", "Del");
            S("sigdir", "Ekrana sığdır", "F");
            S("hat", "İmlecin altındaki hattı vurgula", "`");
            S("global", "Global etiket", "Ctrl+L");
            S("sayfa", "Hiyerarşik sayfa", "S");
            S("sayfa-etiketi", "Hiyerarşik etiket", "H");
            S("bus", "Bus", "B");
            S("bus-girisi", "Bus girişi", "Z");
            S("dugum", "Birleşim noktası", "J");
            S("baglanti", "Bağlantıyı seç", "U");
            S("grupla", "Grupla", "Ctrl+G");
            S("grup-coz", "Grubu çöz", "Ctrl+Shift+G");
            S("bul", "Bul", "Ctrl+F");
            S("degistir", "Bul ve değiştir", "Ctrl+H");
            S("arti", "Artı imleç", "Ctrl+Shift+X");
            S("yazdir", "Yazdır / PDF", "Ctrl+P");

            void P(string id, string title, string keys) => Shortcuts.RegisterPage(Pcb, "pcb." + id, "PCB sayfası", title, keys);
            P("rota", "Rota çiz", "X");
            P("dolgu", "Bakır dolgu çiz", "Z");
            P("yazi", "Yazı ekle", "T");
            P("dolgu-yenile", "Dolguları yeniden hesapla", "B");
            P("katman-tek", "Yalnız etkin katmanı göster", "H");
            P("katman-degistir", "Üst / alt bakır arasında geç", "V");
            P("dondur", "Döndür", "R");
            P("cevir", "Kartın öbür yüzüne çevir", "F");
            P("kilit", "Kilitle / kilidi aç", "L");
            P("tasi", "Taşı", "M");
            P("surukle", "Yollarıyla sürükle", "G");
            P("yol-surukle", "Yol parçasını sürükle", "D");
            P("tum-yol", "Bütün yolu seç", "U");
            P("genislik", "Yol genişliğini değiştir", "W");
            P("ozellik", "Özellikler", "E");
            P("sil", "Sil", "Del");
            P("sigdir", "Ekrana sığdır", "Home");
            P("dolgu-bosalt", "Dolguları boşalt", "Ctrl+B");
            P("olc", "Ölç", "Ctrl+Shift+M");
            P("olcu", "Ölçü çizgisi", "Ctrl+Shift+H");
            P("grupla", "Grupla", "Ctrl+G");
            P("grup-coz", "Grubu çöz", "Ctrl+Shift+G");

            void W(string id, string title, string keys) => Shortcuts.RegisterPage(World, "dunya." + id, "Dünya sayfası", title, keys);
            W("kablo", "Kablo aracı", "K");
            W("bagla", "Bağla aracı", "B");
            W("dondur", "Döndürme adımı kadar döndür (15°; Shift ile geri)", "Ctrl+E");
            W("etkin", "Seçiliyi etkinleştir / devre dışı bırak", "Alt+Shift+A");
            W("hepsini-sec", "Hepsini seç", "Ctrl+A");
            W("bos-nesne", "Boş nesne oluştur", "Ctrl+Alt+N");
            W("bos-alt", "Seçilinin altına boş nesne", "Alt+Shift+N");
            W("bos-ust", "Seçileni boş bir üst nesnenin altına al", "Ctrl+Shift+G");
            W("tutamac-tasi", "Taşı tutamacı", "W");   // [gizmo] Unity's keys
            W("tutamac-dondur", "Döndür tutamacı", "E");
            W("tutamac-olcekle", "Ölçekle tutamacı", "R");
            W("tutamac-hepsi", "Taşı, döndür, ölçekle tutamaçları", "Y");
            W("tutamac-yok", "Yalnız seç (tutamaçsız)", "Q");
            W("kopyala", "Kopyala (takılı olanlarla)", "Ctrl+C");   // [hierarchy]
            W("kes", "Kes", "Ctrl+X");
            W("yapistir", "Yapıştır", "Ctrl+V");
            W("yapistir-ustune", "Seçilinin üstüne takılı olarak yapıştır", "Ctrl+Shift+V");
            W("adlandir", "Yeniden adlandır", "F2");
            W("gorunume-tasi", "Görünüme taşı", "Ctrl+Alt+F");
            W("cogalt", "Çoğalt", "Ctrl+D");
            W("sil", "Sil", "Del");
            W("tutamac-dikdortgen", "Dikdörtgen tutamacı", "T");
            W("takip", "Kamera seçili nesneyi izlesin", "Shift+F");
            W("ekle", "Ekle menüsü", "Shift+A");
            W("eslestir", "Eşleme aracı", "H");
            W("olc", "Ölç", "M");
            W("firca", "Seçim fırçası", "C");
            W("secimi-cevir", "Seçimi ters çevir", "Ctrl+I");
            W("gorunum-menusu", "Görünüm menüsü (basılı tutun ya da dokunun)", "Z");   // [men-pasta]
            W("katmanlar", "Sahne katmanları menüsü", "`");
            W("gorunume-hizala", "Seçiliyi görünüme hizala", "Ctrl+Shift+F");
            W("calistir", "Çalıştır / duraklat", "F5");
            W("durdur", "Durdur", "Shift+F5");
            W("render", "Render", "Ctrl+F5");
            W("odakla", "Seçiliye ya da her şeye odaklan", "F");
            W("sigdir", "Hepsini sığdır", "Home");   // [ortak-tus] as on the other pages
            W("bul", "Bul", "Ctrl+F");
            W("kayit", "Kayıt al / bitir", "Ctrl+R");

            // The code page: keys with a modifier or function keys (plain letters go into the code).
            void C(string id, string title, string keys) => Shortcuts.RegisterPage(Code, "kod." + id, "Kod sayfası", title, keys);
            C("derle", "Derle", "F7");
            C("yukle", "Karta yükle ve çalıştır (durmuşken: devam)", "F5");
            C("adim", "Hata ayıklama: satırı geç", "F10");
            C("icine", "Hata ayıklama: işlevin içine gir", "F11");
            C("disina", "Hata ayıklama: işlevden çık", "Shift+F11");
            C("bul", "Bul", "Ctrl+F");   // [kod-bul-degistir] Editor/CodeEditor.Find.cs
            C("degistir", "Bul ve değiştir", "Ctrl+H");
            C("sonraki", "Sonraki eşleşme", "F3");
            C("onceki", "Önceki eşleşme", "Shift+F3");

            void M(string id, string title, string keys) => Shortcuts.RegisterPage(Model, "parca." + id, "Parça sayfası", title, keys);
            M("kip", "Nesne / düzenleme kipi", "Tab");
            M("ekle", "Ekle menüsü", "Shift+A");
            M("hepsi", "Hepsini seç", "A");
            M("tasi", "Taşı", "G");
            M("dondur", "Döndür", "R");
            M("olcekle", "Ölçekle", "S");
            M("disari", "Dışarı çek (düzenleme kipi)", "E");
            M("icine", "İçe kaydır (düzenleme kipi)", "I");
            M("bicak", "Bıçak", "K");
            M("halka", "Halka kesimi (düzenleme kipi)", "Ctrl+R");
            M("pah", "Pah (düzenleme kipi)", "Ctrl+B");
            M("cogalt", "Çoğalt", "Shift+D, Ctrl+D");   // [ortak-tus] Ctrl+D as on the other pages
            M("sigdir", "Hepsini sığdır", "Home");
            M("bul", "Bul", "Ctrl+F");
            M("birlestir", "Birleştir", "Ctrl+J");
            M("sil", "Sil", "X");
            M("gizle", "Gizle", "H");
            M("golgeleme", "Görünüm menüsü (basılı tutun ya da dokunun)", "Z");   // [parca-pasta]
            M("arac-menusu", "Araç menüsü (basılı tutun ya da dokunun)", "Q");
            M("sec-araci", "Seçim aracı", "W");
            M("adlandir", "Yeniden adlandır", "F2");
            M("yan-panel", "Yan panel", "N");
            M("raf", "Araç rafı", "T");
            M("cevir", "Seçimi ters çevir", "Ctrl+I");
            M("birak", "Seçimi kaldır", "Alt+A");
            M("ust", "Ebeveyn yap", "Ctrl+P");
            M("ust-kaldir", "Ebeveyni kaldır", "Alt+P");
            M("digerlerini-gizle", "Diğerlerini gizle", "Shift+H");
            M("goster", "Hepsini göster", "Alt+H");
            M("tel-kafes", "Tel kafes", "Shift+Z");
            M("xray", "X-ray", "Alt+Z");
        }
    }
}
