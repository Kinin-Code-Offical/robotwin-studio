using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Mechanics;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Examples
{
    public sealed class WorldTemplate
    {
        public WorldTemplate(string id, string title, string description, Func<WorldDocument> build)
        {
            Id = id;
            Title = title;
            Description = description;
            Build = () => Localized(build());
        }

        /// <summary>
        /// [lang] The example made in the language in use: its title, its objects' and boards' names, and its sketches'
        /// comments and messages (the names are the world's own data from then on, saved with it).
        /// </summary>
        private static WorldDocument Localized(WorldDocument w)
        {
            if (Shell.Lang.Current == "tr") return w;
            w.Title = Shell.Lang.T(w.Title);
            foreach (var o in w.Objects)
            {
                o.Name = Shell.Lang.T(o.Name);
                if (o.Firmware is { } fw) fw.Source = Shell.Lang.Code(fw.Source);
                // A robot's program: English keywords and point names, comments in the language in use.
                if (o.Parameters.TryGetValue("program", out var program))
                {
                    o.Parameters.TryGetValue("points", out var points);
                    var (english, englishPoints) = RobotTwin.CoreSim.Robotics.ArmProgram.ToEnglish(program, points ?? string.Empty, Shell.Lang.T);
                    o.Parameters["program"] = english;
                    if (points != null) o.Parameters["points"] = englishPoints;
                }
            }

            foreach (var d in w.Designs) d.Name = Shell.Lang.T(d.Name);
            return w;
        }

        public string Id { get; }
        public string Title { get; }
        public string Description { get; }
        public Func<WorldDocument> Build { get; }
    }

    /// <summary>Ready-made worlds that show boards, parts, cables and joints working together.</summary>
    public static partial class WorldTemplates   // [objs] ready-part and light worlds in Examples/WorldTemplates.Ready.cs
    {
        private static PartLibrary Lib => PartLibrary.Default;

        /// <summary>[f-acik-su] A lake with waves: a loaded hollow hull and a half-dense buoy riding them (the open water tests' set-ups).</summary>
        private static WorldDocument Lake()
        {
            var w = new WorldDocument { Title = "Göl" };
            var lake = w.AddBody("box", 4, 4, 1, new WorldPose(), "PLA");
            lake.Name = "Göl";
            lake.IsStatic = true;
            lake.Parameters[WorldPhysics.WaterKey] = "water";
            lake.Parameters["water.wave"] = "0.04";
            lake.Parameters["water.wavelength"] = "1.5";
            const double l = 0.3, b = 0.15, h = 0.08, wall = 0.003, load = 0.4;
            double hullMass = 1240 * (l * b * h - (l - 2 * wall) * (b - 2 * wall) * (h - wall));
            var hull = w.AddBody("box", l, b, h, new WorldPose { X = -0.6, Z = 1 - (hullMass + load) / (998.2 * l * b) }, "PLA");
            hull.Name = "Kayık";
            hull.Parameters["shell"] = "true";
            hull.Parameters["wall"] = wall.ToString(System.Globalization.CultureInfo.InvariantCulture);
            hull.MassKg = hullMass;
            var cargo = w.AddBody("box", 0.06, 0.06, 0.03, new WorldPose { X = -0.6, Z = hull.Pose.Z + wall }, "ÇELİK");
            cargo.Name = "Yük";
            cargo.MassKg = load;
            w.Joints.Add(new WorldJoint { Id = w.NextId("J"), Kind = WorldJointKind.Fixed, ObjectA = cargo.Id, ObjectB = hull.Id });
            const double r = 0.06;
            var buoy = w.AddBody("sphere", 2 * r, 2 * r, 2 * r, new WorldPose { X = 0.6, Z = 1 - r }, "PLA");
            buoy.Name = "Şamandıra";
            buoy.MassKg = 0.5 * 998.2 * 4.0 / 3 * Math.PI * r * r * r;
            return w;
        }

        /// <summary>[kumas-zar] A tablecloth over a table and a flag on a pole in the wind (the cloth tests' set-ups).</summary>
        private static WorldDocument Cloth()
        {
            var w = new WorldDocument { Title = "Kumaş" };
            w.Environment.WindX = 6;
            var table = w.AddBody("box", 0.4, 0.4, 0.7, new WorldPose { X = -0.5 }, "AHŞAP");
            table.Name = "Masa";
            table.IsStatic = true;
            var cloth = w.AddBody("box", 0.7, 0.7, 0.0003, new WorldPose { X = -0.5, Z = 0.72 }, "fabric");
            cloth.Name = "Masa örtüsü";
            cloth.MassKg = 0.15 * 0.7 * 0.7;
            cloth.Parameters[WorldPhysics.ClothKey] = "true";
            var pole = w.AddBody("box", 0.02, 0.02, 1.6, new WorldPose { X = 0.5 }, "AHŞAP");
            pole.Name = "Direk";
            pole.IsStatic = true;
            var flag = w.AddBody("box", 0.3, 0.0003, 0.2, new WorldPose { X = 0.66, Z = 1.35 }, "fabric");
            flag.Name = "Bayrak";
            flag.MassKg = 0.15 * 0.3 * 0.2;
            flag.Parameters[WorldPhysics.ClothKey] = "true";
            flag.Parameters["cloth.pin"] = "edge";
            flag.Parameters["cloth.cells"] = "15";
            w.Joints.Add(new WorldJoint { Id = "hoist", Kind = WorldJointKind.Fixed, ObjectA = flag.Id, ObjectB = pole.Id, AnchorX = 0.51, AnchorZ = 1.45 });
            return w;
        }

        public static IReadOnlyList<WorldTemplate> All { get; } = new List<WorldTemplate>
        {
            new WorldTemplate("empty", "Boş atölye", "4 × 3 m zemin, 25 °C. Kartlarınızı ve parçalarınızı ekleyin.", () => new WorldDocument { Title = "Atölye" }),
            new WorldTemplate("two-boards", "Kabloyla bağlı iki kart", "Kendi çizilmiş güç kartı (9 V pil) ile LED kartı ayrı PCB'ler; iki kabloyla birleşince LED yanar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.TwoBoards(Lib)),
            new WorldTemplate("servo-arm", "Arduino ile iki eksenli servo kol", "Arduino Uno kütüphanesiz darbe üreterek iki SG90'ı sürer; ikinci servo birinci servonun koluna vidalı, kol zincirleme döner.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.ServoArm(Lib)),
            new WorldTemplate("z-axis", "Arduino ile step motorlu Z ekseni (vidalı mil)", "Uno, A4988 sürücüyle NEMA 17'yi adım adım döndürür; kaplin T8 vidalı mili çevirir, pirinç somun alüminyum taşıyıcıyı iki Ø8 mil üzerinde LM8UU'larla 40 mm kaldırır ve indirir. Hız rampası kütüphanesiz, kodda; rampasız başlatırsanız motor adım kaçırır.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.ZAxis(Lib)),   // [stepper]
            new WorldTemplate("displays", "Arduino, LCD ve OLED (I²C kablolu)", "Uno, 16×2 LCD, 128×64 OLED ve potansiyometre ayrı parçalar; dört telli I²C kablolarıyla bağlı. Gerçek derlenmiş yazılım iki ekrana da yazar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Displays(Lib)),
            new WorldTemplate("car", "İki tekerlekli araba (gerçek fizik)", "PLA şase, iki TT motor ve tekerlek, bilyeli sarhoş teker, üstte 4×AA pil. Çalıştırınca yerçekimi, sürtünme ve motor yükleriyle zeminde yol alır.", Car),
            new WorldTemplate("sonar", "Ultrasonik mesafe sensörü ve engeller", "HC-SR04 dünyadaki nesnelere gerçekten ölçüm yapar: ışını önündeki ilk nesneye kadar çizilir, mesafe renkle gösterilir. Kutuları sürükleyip yaklaştırın.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Sonar(Lib)),
            new WorldTemplate("motor-wheel", "Pil, motor ve tekerlek", "4×AA pil kutusu kablolarla TT motoru sürer; tekerlek motor miline takılı, motor sehpaya vidalı.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.MotorWheel(Lib, V(TtMount().Pivot))),
            new WorldTemplate("production-line", "Üretim hattı (ayıklama, robot, emniyet)", "Uzun konveyör kutuları ayıklama istasyonuna getirir: fotosel ve PLC'nin sürdüğü pnömatik itici her ikinci kutuyu ret tablasına iter, kalanları robot palete dizer. Acil durdurma ve bakım kapısı emniyet rölesinden geçer: dünyada acil durdurmaya tıklayın, robot ve bant durur; bırakıp Reset'e basınca devam eder.", RobotTwin.CoreSim.Sandbox.FactoryCell.Line),   // [d9-11]
            new WorldTemplate("factory-cell", "Fabrika hücresi (robot kol + konveyör)", "Konveyör kutuları getirir, 6 eksenli kol vakumla alıp palete 3×2×2 dizer; fotosel kolun DI1 girişine, ışık perdesi SAFE girişine kablolu. Öğretme panelinden programı değiştirin.", RobotTwin.CoreSim.Sandbox.FactoryCell.Build),   // [arm]
            new WorldTemplate("scara-cell", "SCARA al-bırak (paralel tutucu)", "SCARA robot yükselticinin üstünde; paralel tutucu dört alüminyum bloğu sürtünmeyle kavrayıp bir sıradan diğerine taşır ve geri getirir.", RobotTwin.CoreSim.Sandbox.FactoryCell.Scara),   // [arm]
            // [radio]
            // [objs]
            new WorldTemplate("prop-stand", "Pervane itki standı", "8520 coreless motorlar 55 ve 65 mm pervaneyle 1S LiPo'dan dönüyor: devir, itki (g), sürükleme torku ve motor akımı canlı okunur.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.PropStand(Lib, V(CorelessMount().Pivot), V(CorelessMount().Axis))),
            new WorldTemplate("mini-drone", "Mini drone kalkışı", "Dört 8520 motor, çapraz CCW/CW pervaneler ve 1S LiPo, 40 g'lık X gövde. İtki ağırlığı geçince havalanır (kontrolcü yok, düz yükselir).", () => RobotTwin.CoreSim.Sandbox.WorldExamples.MiniDrone(Lib, V(CorelessMount().Pivot), V(CorelessMount().Axis), PackCentre("bat-1s-lipo-300"))),
            new WorldTemplate("esp32-quad", "ESP32 dörtlü: fırçasız motorlar, ESC, IMU, kendi yazılımıyla uçuş", "5\" X gövde, dört 2204 2300KV fırçasız motor, 20 A ESC, 5045 pervaneler, 3S 1300 mAh LiPo. ESP32 üzerindeki gerçek uçuş yazılımı MPU-6050'yi I²C'den okur, açı ve hız PID'iyle ESC'lere darbe gönderir: ESC'ler kurulur, gövde kalkar ve düz tutulur. Pili öne kaydırın: ağırlık merkezi kayar, kontrolcü motorları ayrı ayrı ayarlayarak dengeler.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Quad(Lib)),   // [esc]
            new WorldTemplate("shell-box", "Elektronik kutusu: kapaklı içi boş gövde ve sığma denetimi", "120 × 80 × 40 mm PLA kutu, 2 mm duvar, vidalı kapak: içinde Arduino Uno ve dik duran 9 V pil, dışarıda bir servo (kablolar arka delikten). Pil 48 mm: kenardan 10 mm taşar, kapak kapanmaz; sığma denetimi bunu kırmızıyla gösterir. Röntgen ve patlatılmış görünümle içine bakın.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.ShellBox(Lib)),   // [shell]
            new WorldTemplate("motor-glider", "Motorlu planör (İHA): ESP32 uçuş kartı, fırçasız motor, pil ile denge", "1 m planör gerçek bir elektrikli İHA gibi: burunda 2212 1000KV fırçasız motor ve 8×4.5\" pervane (3S'te ~5 N itki), 20 A ESC, ağırlık merkezini burun kurşunu yerine yalnız konumuyla %30'a getiren 3S 850 mAh pil, ESP32 + MPU-6050 uçuş kartı. Elde 2,5 s tutulur (ESC kurulur, IMU kalibre olur), atılır, motorla tırmanır, sonra süzülür.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.MotorGlider(Lib)),   // [uav]
            new WorldTemplate("glider", "Planör: balsa gövde, karbon kuyruk borusu, Arduino Nano + 2 servo", "1 m açıklıklı RC planör gerçek yapısıyla: balsa kabinde 2S LiPo, Arduino Nano, irtifa ve yön servoları ve burun kurşunu; karbon kuyruk borusu boyunca itme çubukları; 6° dihedral Clark Y kanat; 233 g, ağırlık merkezi veterin %33'ünde. 40 m'den 7 m/s ile elden atılır, ~10:1 süzülür; çizim 3 s düz uçup yön dümeniyle hafifçe döner.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Glider(Lib)),   // [aero]
            new WorldTemplate("mecanum", "Mekanum tekerlekli araba (yana kayar)", "Dört TT motor ve A/B mekanum tekerlekler. Ön motorlar düz, arka motorlar ters bağlı: makaraların 45° itişi araba yana kaydırır.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Mecanum(Lib, V(TtMount().Pivot), V(TtMount().Axis))),
            new WorldTemplate("cloth", "Kumaş: masa örtüsü ve rüzgârda bayrak", "Pamuklu örtü masanın üstüne düşer ve kenarlarından sarkar; direğe kenarından bağlı bayrak 6 m/s rüzgârda dalgalanır ve direği çeker. İkisi de parçacıklı kumaş: gerilme, kayma ve eğilme sertliği, sürtünme, hava.", Cloth),   // [kumas-zar]
            new WorldTemplate("lake", "Göl: dalgada kayık ve şamandıra", "4 × 4 m, 1 m derin göl, 4 cm'lik 1,5 m dalgalar. İçi boş PLA kayık çelik yüküyle Arşimet'in derinliğinde yüzer ve dalgada yalpalar; yarı yoğun şamandıra dalgaların yüksekliğinde iner kalkar.", Lake),   // [f-acik-su]
            new WorldTemplate("lights", "Işıklar: LED'ler ve lambalar (karanlık oda)", "Dirençli 5 mm LED'ler, RGB LED (kırmızı + mavi = mor), 3 W güç LED'i, fener ampulü ve 12 V LED şerit karanlık odayı aydınlatır.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Lights(Lib)),
            new WorldTemplate("esp32-mdns", "mDNS ile ad bulma", "Bir ESP32 erişim noktası açar ve isik.local adıyla HTTP servisi duyurur; öbürü ona bağlanıp iki saniyede bir adı ve servisi sorar (ESPmDNS). Adlar ve servisler dünyanın radyo ortamından bulunur, iki ESP32 modunda da.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.MdnsPair(Lib)),   // [mdns]
            new WorldTemplate("esp32-internet", "İnternete bağlı iki kart", "Modem ve dünyanın internet sunucusu: bir ESP32 saniyede bir sayacı sunucuya gönderir (HTTP POST) ve saati NTP'den alır, öbürü sayacı okur ve okuyabildiği sürece LED'ini yakar. Sunucu MQTT aracısı ve TLS de sunar; iki ESP32 modunda da çalışır.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.InternetPair(Lib)),   // [netsrv]
            new WorldTemplate("hydraulic-press", "Hidrolik silindir (PLC ile)", "Hidrolik ünite (8 cm³ pompa, 100 bar) 4/3 valfli Ø40 × 200 mm'lik bir silindiri besler; PLC silindiri uç sensörlerine kadar ileri ve geri sürer, strokları sayar. Strok süresi pompanın debisinden, uçtaki kuvvet emniyet valfinin basıncından gelir.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.HydraulicPress(Lib)),   // [hydr]
            new WorldTemplate("esp32-espnow", "ESP-NOW ile iki kart", "İki ESP32 40 cm arayla ESP-NOW konuşur: verici her 200 ms'de bir sayacı yayınlar, alıcı gelen sayıyı sinyal gücüyle yazar ve mavi LED'inde gösterir. Çerçeveler dünyanın radyo ortamından geçer (mesafe, duvarlar, sönümleme), iki ESP32 modunda da.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.EspNowPair(Lib)),   // [espnow]
            new WorldTemplate("esp32-neopixel", "NeoPixel şerit (ESP32)", "ESP32, IO5'e bağlı 8 LED'lik WS2812B şeritte gökkuşağı döndürür (Adafruit_NeoPixel, iki modda da). Şerit 5 V'u kartın VIN'inden alır ve renklerine göre akım çeker; oda loş, LED'ler parlar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.NeoPixel(Lib)),
            new WorldTemplate("trafik-isigi", "Trafik ışığı ve yaya butonu (ESP32)", "ESP32 araç (kırmızı, sarı, yeşil) ve yaya (kırmızı, yeşil) LED'lerini 220 Ω dirençlerle sürer. Yaya butonu (iç pull-up, toprağa) geçiş ister: en az 4 s yeşilden sonra sarı, kırmızı, yayaya 5 s yeşil, yanıp sönen yeşil, kırmızı + sarı. Buton 3. saniyede basılır; uygulamada istediğiniz an tıklayabilirsiniz.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.TrafficLight(Lib)),
            new WorldTemplate("ps5-car", "Kumandalı araba (ESP32 + PS5 kumanda)", "Arabanın kendi kartı var: ESP32 ve DRV8833 vidalı klemensli taşıyıcı PCB'de, USB-C ile şarj edilen 2S 18650 paketle çalışır (bilgisayara bağlı değil). Motorlar gerçek bir kitteki gibi aynalı takılı, iki mil tek aks üzerinde. Kartı seçip 'Kartı düzenle' ile devresini, PCB'sini ve Bluepad32 kodunu açın. R2 gaz, L2 geri, sol çubuk direksiyon. Kumanda: bilgisayara USB ya da Bluetooth ile bağlı gerçek DualSense, yoksa ekrandaki sanal kumanda (klavye: W/S gaz, A/D direksiyon).", Ps5Car),
            new WorldTemplate("kapali-gezgin", "Kapalı gövdeli gezgin: kablo delikleri, ESP32 kare çizer", "Elektronik (4×AA, ESP32, DRV8833) vidalı kapaklı 120 × 70 mm PLA kutuda. Motor kabloları kutunun arka duvarındaki 10 mm'lik delikten çıkar, şasenin boş arka kenarından alttaki motorlara iner; kablolar duvarların içinden değil, delikten geçer. ESP32 süreyle kare çizer: 1,6 s ileri, yerinde çeyrek dönüş.", EnclosedRover),   // [route]
            new WorldTemplate("ps5-plane", "PS5 kumandalı uçak: pistten kalkış, ESP32 uçuş kartı", "1 m'lik eğitim uçağı asfalt pistin başında duruyor: balsa kabin, karbon kuyruk borusu, kanatçıklı Clark Y kanat, itme çubuklu irtifa ve yön dümenleri, burun ve ana tekerlekleri serbest dönen üç tekerlekli iniş takımı, 2212 fırçasız motor, 8×4,5\" pervane, 3S LiPo, ESP32 + MPU-6050 uçuş kartı (Bluepad32). Options (klavyede Enter) motoru kurar; R2 (F) gaz, sağ çubuk (I/J/K/L) yatış ve yunuslama, sol çubuk (A/D) yön dümeni, △ (R) Dengeli / Manuel mod, ✕ (Space) motoru keser. Hız ~10 m/s'yi geçince çubuğu geri çekin, uçak kalkar. Bluetooth menzili dışına çıkarsa motor kesilir ve uçak daire çizerek süzülür. Kamera: Pilot gözü.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Ps5Plane(Lib)),   // [ps5plane]
            new WorldTemplate("water-rocket", "Su roketi: 2 L PET şişe, 0.6 L su, 4 bar", "Rampadaki şişe 0.5 s sonra bırakılır: basınçlı hava önce suyu 21.5 mm ağızdan Bernoulli hızıyla iter (~0.1 s, yüzlerce newton itki), sonra kalan hava püskürür. Kütle düşer, sürükleme ve üç kanatçığın kaldırma kuvveti roketi dik tutar. Suyu ya da basıncı değiştirin; 9 bar'ı aşan basınçta PET şişe patlar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.WaterRocket(Lib)),   // [gas]
            new WorldTemplate("sugar-motor", "Katı yakıtlı motor test standı (KNSB)", "Alüminyum gövdede iki BATES şeker yakıt tanesi, 6 mm boğazlı genişleyen lüle. 0.1 s'de ateşlenir; yanma hızı basınca bağlı (r = a·pⁿ), basınç yanma yüzeyi ile lüle akışının dengesinden çıkar, itki ve yanma süresi buradan gelir. Boğazı küçültün: basınç yükselir, gövde patlar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.SugarMotorStand(Lib)),   // [gas]
            new WorldTemplate("solid-rocket", "Katı yakıtlı roket: e-kibritle fırlatma ve paraşüt", "41 mm karton gövde, ogive burun, üç kontrplak kanatçık ve iki BATES tanesiyle KNSB motor (≈127 N·s, G sınıfı). Rampadaki 9 V pil ve 2 s geri sayımla kapanan anahtar e-kibriti devreden ateşler; ateşleyicinin sıcak gazı yakıt yüzeyini ısıtır, yüzey tutuşma sıcaklığına çıkınca alev yayılır. Roket ~1 km'ye çıkar, tepe noktasında 45 cm paraşüt açılır. Görünüm → Isı kamerası motorun ısınmasını gösterir.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.SolidRocket(Lib)),   // [gas][launch]
            new WorldTemplate("surfaces", "Malzeme ve yüzey vitrini", "Ahşap damarı, karbon örgü, fırçalanmış ve parlatılmış alüminyum, siyah eloksal, paslı çelik, kraft karton, kauçuk ve 0,2 mm katmanlı PLA baskı yan yana. İki özdeş alüminyum blok 150 °C'den soğumaya bırakılır: yalnız yüzeyleri farklıdır. Eloksal blok (ε 0,85) ışınımla da ısı verir ve parlatılmış bloktan (ε 0,05) belirgin biçimde hızlı soğur; Görünüm → Isı kamerası farkı gösterir.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Surfaces(Lib)),   // [surface]
            new WorldTemplate("containers", "Kap ve bilyeler: içi boş parçalar", "Modelleyicide yapılmış 2.5 mm duvarlı bir tepsi ve dik bir boru. Fizik içi boş parçaları dışbükey parçalara (zemin ve duvarlar, boru dilimleri) ayırır: çelik bilyeler ve tahta küpler tepsinin iç zeminine düşer, borunun üstünden bırakılan bilye deliğin içinden yere iner. Görünüm → Çarpışma şekilleri parçaları gösterir.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Containers(Lib)),   // [hull] concave
            new WorldTemplate("su-bardagi", "Su bardağı: servo suyu döker", "ESP32 yan yatırılmış bir SG90'ın kolundaki cam bardağı 3 saniyede 90° devirir; 193 ml su kâseye dökülür, bardak geri dikilir. Su parçacıklarla çözülür: gerçek yoğunluk, viskozite ve yüzey gerilimi; duvarlara basıncı ve bardağa ağırlığı gerçek. Render'da daha çok parçacıkla tam hesaplanır.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.GlassPour(Lib)),
            new WorldTemplate("esnek-govdeler", "Esnek gövdeler: cetvel, plaka, kemer, bimetal", "Bir ucundan tutulan 300 mm çelik cetvel ucundaki 20 g ile eğilir; bir kenarından tutulan alüminyum plaka köşesindeki 50 g ile hem eğilir hem burulur; çeyrek daire çelik kemer kendi ağırlığını taşır; invar ve pirinç bimetal şerit 120 °C'de yerleştirildi, kıvrıktır ve soğudukça düzelir. Denetçide her birinin sehimi, momenti, gerilmesi ve akmaya göre güvenliği canlı okunur.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.FlexShowcase(Lib)),
            new WorldTemplate("buhar-kapak", "Buhar: kaynayan su ve soğuk kapak", "900 °C'lik çelik taş 99 °C suya bırakılır ve onu kaynatır. Buhar yükselir, odanın havasıyla karışınca görünür sise döner, yukarıda yeniden buharlaşır. Bardağın yarısını örten çelik kapağın altında yoğuşur, gizli ısısını kapağa verir ve damla olup suya döner. Kaplamalar (`) → Buhar yoğunluğu havadaki görünmez buharı da gösterir.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.SteamLid(Lib)),
            new WorldTemplate("sarkac", "Sarkaç: periyot ve sönüm", "280 mm alüminyum lama ve Ø40 çelik top, rulmanlı milde 30°'den bırakılır. Periyodu bileşik sarkaç formülüne (T = 2π√(I/mgh), büyük genlik düzeltmesiyle ≈ 1,11 s) uyar; hava sürüklemesi ve yatak sürtünmesiyle yavaşça söner.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Pendulum(Lib)),
            new WorldTemplate("kagit-dusurme", "A4 kâğıt düşürme", "80 g/m²'lik A4 kâğıt 1,5 m yükseklikten hafifçe eğik bırakılır. Hava onu sallar ve yavaşlatır: düz düşen bir kâğıdın son hızından (1,05 m/s) yavaş iner, yaklaşık 1,6 s'de yerdedir ve orada yatar. Düşen plaka modeli: ötelenmesinden ve dönüşünden gelen kaldırma, açısına göre sürüklenme, taşıdığı hava.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.PaperDrop(Lib)),   // [d20-1]
            new WorldTemplate("su-alti-robotu", "Su altı robotu", "Su tankında kendi pervanesiyle ilerleyen küçük su altı robotu: kapalı gövde suyundan %5 ağır, burnunda 8520 motor ve 55 mm pervane, sırtında 1S LiPo. Pervane suyun yoğunluğunda çalışır: motoru havadakinin onda birinin altına yavaşlar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.UnderwaterRov(Lib)),   // [d20-16]
            new WorldTemplate("kizaran-tel", "Kızaran tel ve ark", "Seri bağlı iki 12 V akü (24 V) 2,2 Ω'luk yükü bir kalın (AWG 14) ve bir ince (AWG 36) kabloyla besler. Aynı akım kalın kabloyu ısıtmaz; ince kablonun yalıtımı yumuşar, dumanlanır ve yanar, bakırı kızıldan sarıya parlar ve erir, kopan uçlar arasında kısa bir ark çakar.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.GlowingWire(Lib)),   // [tel-isinma]
            // [sense] Examples/SenseTemplates.cs
            new WorldTemplate("line-follower", "Çizgi izleyen robot (mat, solmuş, parlak bant)", "Arduino Uno + 5 kanallı TCRT5000 modülü 6 mm yükseklikte, DRV8833 ve iki TT motor. Pist mat bantta sorunsuz; solmuş bantta sensörler beyaz görür, parlak bant pencere ışığını sensöre yansıtır ve robot çizgiyi kaybeder.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.LineFollower(Lib, V(TtMount().Pivot), TtMount().Height)),
            new WorldTemplate("sensor-rover", "Sensör gezgini (kamera, LiDAR, GPS, IMU)", "Duvarlı odada daire çizen gezgin: OV2640 kamera kendi çözünürlüğüyle görür, 360° LiDAR taraması çizilir, GPS/IMU/pusula/enkoder okumaları Sensörler panelinde canlı.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.SensorRover(Lib)),
            new WorldTemplate("camera-line", "ESP32 + OV2640 kamera ile bant bulma", "Direkteki kamera pisti yukarıdan görür; ESP32 çizimi esp_camera.h ile 160×120 gri kare alır, en koyu sütunu bant sayar. Işığı azaltınca pozlama, kazanç ve gürültü değişir.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.CameraLine(Lib)),
            new WorldTemplate("wind-lab", "Rüzgâr, fan, konveyör ve ifadeler", "Türbülanslı rüzgâr, bir masa fanının üflediği pinpon topu, konveyör bölgesi, ifadeyle havada tutulan plaka ve mıknatısa çekilen bilye. Ortam ve Betikler sekmelerine bakın.", RobotTwin.CoreSim.Sandbox.WorldExamples.WindLab),   // [sdk]
            // [terrain] sculpted terrain worlds (Examples/TerrainTemplates.cs)
            new WorldTemplate("arazi-parkuru", "Arazi parkuru", "10 × 6 m engebeli dış mekân: tepeler, asfalt yol, hız kesiciler, bordür, çakıl, çamur ve kum (gerçek batma ve kayma), rampa, merdiven, koniler, kayalar, ağaçlar. Araba yolun başında.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Parkour(Car)),
            new WorldTemplate("kapali-atolye", "Kapalı atölye", "6 × 4 m fayans zemin; kauçuk paspas, halı, beton ve ıslak zemin bölgeleri, duvarlar, rampa ve basamaklar. Araba fayansın üstünde.", () => RobotTwin.CoreSim.Sandbox.WorldExamples.Workshop(Car))
        };

        public static WorldTemplate? Find(string id)
        {
            foreach (var t in All)
            {
                if (t.Id == id) return t;
            }

            return null;
        }

        /// <summary>The car, laid out for the detailed TT motor model (its shaft position and gearbox height).</summary>
        private static WorldDocument Car()
        {
            var (pivot, _, height) = World.ObjectModels.Mount(Lib, "motor-tt");
            return pivot.Y > 0.005
                ? RobotTwin.CoreSim.Sandbox.WorldExamples.Car(Lib, height, pivot.X, pivot.Z, pivot.Y)
                : RobotTwin.CoreSim.Sandbox.WorldExamples.Car(Lib);
        }

        /// <summary>
        /// [radio] The gamepad car (CoreSim WorldExamples.GamepadCar): its controller board is a real design
        /// (schematic, routed PCB, Bluepad32 firmware) running on the car's own battery, laid out for the
        /// detailed TT motor model so each wheel sits on its shaft and both shafts share one axle.
        /// </summary>
        /// <summary>[route] The enclosed rover, laid out for the detailed TT motor model like the car.</summary>
        private static WorldDocument EnclosedRover()
        {
            var (pivot, _, height) = World.ObjectModels.Mount(Lib, "motor-tt");
            return pivot.Y > 0.005
                ? RobotTwin.CoreSim.Sandbox.WorldExamples.EnclosedRover(Lib, height, pivot.X, pivot.Z, pivot.Y)
                : RobotTwin.CoreSim.Sandbox.WorldExamples.EnclosedRover(Lib);
        }

        private static WorldDocument Ps5Car()
        {
            var (pivot, _, height) = World.ObjectModels.Mount(Lib, "motor-tt");
            return RobotTwin.CoreSim.Sandbox.WorldExamples.GamepadCar(Lib, height, pivot.X, pivot.Z, pivot.Y);
        }
    }
}
