using System;
using System.Collections.Generic;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [limits] What each part's simulation model leaves out or simplifies, said plainly next to what it does: the
    /// library's specification table and the part's inspector show them, so a result is read for what the model is.
    /// </summary>
    public static class ModelLimits
    {
        private const string SlidingContact = "Kontağın kayarak ve kirle değmesi (birkaç ohm'luk ara değerler) yok: değen kontak hemen kendi direncindedir.";
        private const string NoWelding = "Kontak kaynaması yok: büyük bir kapanış akımı kontağı yapıştırmaz.";

        private static readonly string[] Junction = { "Ters toparlanma süresi ve yüksek frekansta paket endüktansı yok." };

        private static readonly Dictionary<string, string[]> ByPart = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["resistor"] = new[] { "Isıl gürültü ile bacakların endüktansı ve kapasitesi yok." },
            ["potentiometer"] = new[] { "Silecek temas gürültüsü ve aşınma yok.", "Direnç yolunun ısınması tek noktayla izlenir: en sıcak yerin son sıcaklığı doğrudur, oraya varışı yaklaşıktır." },
            ["capacitor"] = new[] { "Seramikte gerilimle kapasite düşmesi (DC bias) ve dielektrik soğurma yok." },
            ["electrolytic"] = new[] { "Yaşlanma (elektrolitin kuruması) yok." },
            ["inductor"] = new[] { "Doyma ferrit makara çekirdeğinkidir ve doyma akımı verilmişse hesaplanır: ısınınca doyma akımı düşmez; çekirdek kaybı ve histerezis yok." },
            ["diode"] = Junction,
            ["schottky"] = Junction,
            ["zener"] = Junction,
            ["led"] = new[] { "Işık çıkışı akımla doğru orantılı sayılır: yüksek akımda verimin düşmesi (droop) yok." },
            ["npn"] = new[] { "Ebers–Moll tabanlı: yüksek akımda beta düşmesi ve taban direnci yok." },
            ["pnp"] = new[] { "Ebers–Moll tabanlı: yüksek akımda beta düşmesi ve taban direnci yok." },
            ["darlington"] = new[] { "Ebers–Moll tabanlı: yüksek akımda beta düşmesi ve taban direnci yok." },
            ["nmos"] = new[] { "Seviye 1 (Shichman–Hodges): kısa kanal etkileri, eşik altı iletim ve eşiğin sıcaklıkla kayması yok." },
            ["pmos"] = new[] { "Seviye 1 (Shichman–Hodges): kısa kanal etkileri, eşik altı iletim ve eşiğin sıcaklıkla kayması yok." },
            ["timer555"] = new[] { "25 °C'deki tipik değerler: eşikler, gecikme ve çıkış düşümü sıcaklıkla kaymaz; anahtarlarken beslemeden çektiği kısa akım darbesi yok." },
            ["opamp"] = new[] { "Makro model: giriş kutuplama akımı, gürültü ve ikinci kutup yok." },
            ["regulator"] = new[] { "Doğrusal regülatörün besleme bastırması (PSRR) frekansla değişmez; çıkış empedansı (yük geçici tepkisi) LM7805'te veri sayfasının eğrisinden, AMS1117 ve LD1117'de sonsuz hızlı döngüyle." },
            ["buck-module"] = new[]
            {
                "Anahtarlama periyodu üzerinden ortalamalı model: çıkış dalgalanması (ripple) ve EMI yok.",
                "Döngü çipin kendi kompanzasyonu değil, genel bir PI; kesintili iletim (DCM) yalnızca akımın sıfırda durmasıyla gösterilir."
            },
            ["boost-module"] = new[]
            {
                "Anahtarlama periyodu üzerinden ortalamalı model: çıkış dalgalanması (ripple) ve EMI yok.",
                "Döngü çipin kendi kompanzasyonu değil, genel bir PI; kesintili iletim (DCM) yalnızca akımın sıfırda durmasıyla gösterilir."
            },
            ["battery"] = new[] { "Paketin hücreleri birbirinin aynıdır: aralarında dengesizlik yok. Dururken kendi kendine boşalma yok." },
            ["dc-motor"] = new[] { "Fırça ve komütasyon dalgalanması ile demirin doyması yok." },
            ["servo"] = new[] { "İç denetleyici ve dişli boşluğu sadeleştirilmiş; potansiyometre gürültüsü yok." },
            ["stepper"] = new[] { "Mıknatısın sıcaklıkla zayıflaması ve sargıların doyması yok; rezonans yalnızca mekanikten gelir." },
            ["l298n"] = new[]
            {
                "Anahtarlama periyodu üzerinden ortalamalı: motor akımının dalgalanması yok.",
                "Akım ölçme ayakları (sense) toprağa bağlıdır; boştaki akım beslemeyle orantılı sayılır."
            },
            ["tb6612fng"] = new[] { "Anahtarlama periyodu üzerinden ortalamalı: motor akımının dalgalanması yok." },
            ["a4988"] = new[] { "Kıyıcı (chopper) PWM'i ortalamalı: faz akımının dalgalanması ve azalma kiplerinin (yavaş/karışık) ayrıntısı yok." },
            ["drv8825-stepper"] = new[] { "Kıyıcı (chopper) PWM'i ortalamalı: faz akımının dalgalanması ve azalma kiplerinin (yavaş/karışık) ayrıntısı yok." },
            ["tmc2209"] = new[]
            {
                "Kıyıcı (chopper) PWM'i ortalamalı: faz akımının dalgalanması ve azalma kiplerinin ayrıntısı yok.",
                "Yalnızca bağımsız kip: UART ayarları, StallGuard, CoolStep ve StealthChop'un sessizliği yok."
            },
            ["button"] = new[] { SlidingContact },
            ["switch"] = new[] { SlidingContact, NoWelding },
            ["relay"] = new[] { SlidingContact, NoWelding },
            ["limit-switch"] = new[] { SlidingContact },
            ["lamp"] = new[] { "Flaman düz bir tel sayılır: sarmalın kendini örtmesi ve dolgu gazının iletimi yok; ömrü (tungstenin buharlaşması) yok." },
            ["hc-sr04"] = new[] { "Yumuşak ve gözenekli yüzeylerin sesi yutması ile birden çok kez seken yankılar yok." },
            ["arduino-uno"] = new[] { "ATmega328P komut düzeyinde çalışır; bazı çevre birimlerinin analog ayrıntıları (ADC örnekleme kapasitesi, saat sapması) sadeleştirilmiş." },
            ["arduino-nano"] = new[] { "ATmega328P komut düzeyinde çalışır; bazı çevre birimlerinin analog ayrıntıları (ADC örnekleme kapasitesi, saat sapması) sadeleştirilmiş." },
            ["esp32-devkit-v1"] = new[] { "Hızlı kipte Arduino API'si modellenir; donanım kipinde çekirdek öykünülür. Wi-Fi ve BLE radyosu iki kipte de bir modeldir." },
            ["esp32-devkitc"] = new[] { "Hızlı kipte Arduino API'si modellenir; donanım kipinde çekirdek öykünülür. Wi-Fi ve BLE radyosu iki kipte de bir modeldir." },
            ["bare-wire"] = new[] { "Düz, yatay bir tel durgun havada: sarılmış telin kendini örtmesi ve tutucularına giden ısı yok." },
            ["mcb"] = new[] { "Isıl açtırma tek zaman sabitli bir bimetal, manyetik eşik eğrinin bandının ortası; kontak arksız açılır (ark hücresi)." },
            ["rcd"] = new[] { "Yalnız AC tipi: sinüs kaçağı; DC ve darbeli kaçak (A, B tipi) ayrımı yok. Test düğmesi yok." },
            ["fuse-box"] = new[] { "Yollar ortak girişten ayrı sigortalardır: kutunun kendi ısınması ve yollar arası ısı yok." },
            ["fuse"] = new[] { "I²t ısınma modeli: üreticinin erime eğrisinin biçimi ve ark süresi yok.", "Kendini sıfırlayan tip (gövde: ptc) her atmada biraz daha dirençli kalmaz; veri sayfası bir saat sonra ilk direncinin iki katına kadar izin verir." },
        };

        /// <summary>What the model of a part leaves out or simplifies; empty when nothing is noted.</summary>
        public static IReadOnlyList<string> Of(string? partId) =>
            partId != null && ByPart.TryGetValue(partId, out var notes) ? notes : Array.Empty<string>();
    }
}
