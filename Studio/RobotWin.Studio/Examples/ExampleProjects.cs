using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Mechanics;

namespace RobotWin.Studio.Examples
{
    public sealed class ExampleProject
    {
        /// <summary>One of the core's circuits, by its name (<see cref="CircuitExamples"/>).</summary>
        public ExampleProject(string id, string title, string description, string level, string icon)
            : this(id, title, description, level, icon, () => CircuitExamples.Drawn(id, PartLibrary.Default)!)
        {
        }

        public ExampleProject(string id, string title, string description, string level, string icon, Func<Schematic> build, string page = "schematic")
        {
            Page = page;
            Id = id;
            Title = title;
            Description = description;
            Level = level;
            Icon = icon;
            // [lang] the circuit made in the language in use: its title is its own data from then on
            Build = () =>
            {
                var sch = build();
                if (Shell.Lang.Current != "tr")
                {
                    sch.Title = Shell.Lang.T(sch.Title);
                    if (!string.IsNullOrEmpty(sch.MainBoardName)) sch.MainBoardName = Shell.Lang.T(sch.MainBoardName);
                    foreach (var p in sch.Parts.Where(p => !string.IsNullOrEmpty(p.BoardName))) p.BoardName = Shell.Lang.T(p.BoardName);
                }

                SchematicTidy.Apply(sch, PartLibrary.Default);   // [ui-sema-hiyerarsi] supplies and ground as symbols, near pairs as wires
                return sch;
            };
        }

        public string Id { get; }
        public string Title { get; }
        public string Description { get; }
        public string Level { get; }
        public string Icon { get; }
        public Func<Schematic> Build { get; }

        /// <summary>Page to open after loading ("schematic" or "assembly").</summary>
        public string Page { get; }
    }

    /// <summary>Ready-made circuits that show what the simulator does, drawn with real wiring.</summary>
    public static class ExampleProjects
    {
        public static IReadOnlyList<ExampleProject> All { get; } = new List<ExampleProject>
        {
            new ExampleProject("led-button", "LED ve Buton", "9 V pil, akım sınırlama direnci ve buton. Butona basın, LED yansın; direnci silip LED'i yakın.", "Başlangıç", "I.Bolt"),
            new ExampleProject("arduino-blink", "Arduino: Gerçek Firmware", "Uno gerçek derlenmiş Blink + Serial firmware'ini çalıştırır: D13'teki LED 1 sn yanıp söner, Seri Monitör'e mesaj yazar.", "Başlangıç", "I.Chip"),
            new ExampleProject("arduino-displays", "Arduino: LCD + OLED Ekran", "Gerçek derlenmiş firmware I²C üzerinden 16×2 LCD'ye metin, SSD1306 OLED'e grafik çizer. Potansiyometreyi çevirin.", "Orta", "I.Chip"),
            new ExampleProject("esp32-dimmer", "ESP32: PWM Işık Ayarı", "ESP32 DevKit V1, IO34'teki potansiyometreyi ADC ile okur ve IO25'teki LED'in parlaklığını LEDC PWM ile ayarlar. Kart üstündeki mavi LED yanıp söner.", "Başlangıç", "I.Chip"),
            new ExampleProject("esp32-neopixel", "ESP32: NeoPixel Gökkuşağı", "ESP32 DevKit V1, IO5'e bağlı 8 LED'lik WS2812B şeridinde gökkuşağı döndürür (Adafruit_NeoPixel, RMT); IO34'teki potansiyometre parlaklığı ayarlar. Şerit renklerine göre 5 V'tan akım çeker.", "Başlangıç", "I.Chip"),
            new ExampleProject("pico-dual-core", "Pico: İki Çekirdek", "Raspberry Pi Pico iki çekirdeğiyle: çekirdek 0 GP26'daki potansiyometreyi ADC ile okur ve GP15'teki LED'in parlaklığını PWM ile ayarlar, çekirdek 1 kart üstündeki yeşil LED'i (GP25) kendi başına yakıp söndürür.", "Orta", "I.Chip"),
            new ExampleProject("nucleo-pot-imu", "STM32 Nucleo: Potansiyometre, LED ve IMU", "STM32 Nucleo-F401RE ile: A0'daki potansiyometre kartın LD2 LED'inin parlaklığını ayarlar (D13, TIM2'nin PWM'i), D14/D15'teki MPU-6050'nin ivmesinden kartın eğimi ST-LINK'in seri portuna yazılır.", "Orta", "I.Chip"),
            new ExampleProject("bluepill-timer-servo", "STM32: Zamanlayıcı ve Servo", "STM32 Blue Pill'in zamanlayıcılarıyla: TIM1 PA8'deki servoyu 50 Hz'de PA0'daki potansiyometreye göre sürer, TIM2'nin kesmesi PC13'teki LED'i kendi başına yakıp söndürür.", "Orta", "I.Chip"),
            new ExampleProject("motor-driver", "MOSFET ile Motor Sürme", "490 Hz PWM, lojik seviye MOSFET, serbest dolaşım diyodu ve 25GA-370 motor. Hız ve akımı izleyin.", "Orta", "I.Rotate"),
            new ExampleProject("opamp-amp", "Op-Amp Yükselteç", "TL072 ile 11× evirmeyen yükselteç. Giriş ve çıkışı osiloskopta karşılaştırın.", "Orta", "I.Scope"),
            new ExampleProject("power-7805", "7805 Güç Kaynağı", "12 V akü, 7805 regülatör ve yük. Yükü artırın, ısınmayı ve termal kapanmayı görün.", "Orta", "I.Bolt"),
            new ExampleProject("rc-filter", "RC Alçak Geçiren Filtre", "1 kHz kare dalga, 1 kΩ ve 1 µF: zaman sabitini osiloskopta görün.", "Başlangıç", "I.Scope"),
            new ExampleProject("relay-lamp", "Röle ile Lamba", "Buton → 2N2222 → röle bobini; röle kontağı 12 V lambayı yakar. Flyback diyodu dahil.", "Orta", "I.Pcb"),
            new ExampleProject("nand-logic", "NAND Kapısı", "İki anahtar, pull-down dirençleri ve 74HC00. Doğruluk tablosunu deneyin.", "Başlangıç", "I.Chip"),
            new ExampleProject("front-panel", "İki Kart: Ön Panel", "Ana karttaki 5 V kaynak ve 330 Ω direnç, ön paneldeki LED'i iki pinli bir kablo demetiyle (J1 ⇄ J2) yakar. PCB sayfasında kartlar arasında geçin; ERC her hattın kart değiştirirken demetten geçtiğine bakar.", "Orta", "I.Chip"),
            new ExampleProject("line-follower", "Araç: Çizgi İzleyen", "İki TCRT5000, 74HC04 ve TB6612 ile analog çizgi izleyen araba. 3D pistte sürüşü, motor akımını ve ısınmayı izleyin.", "İleri", "I.Cube",
                () => VehicleTemplates.LineFollower(PartLibrary.Default), "assembly"),
            new ExampleProject("obstacle-avoider", "Araç: Engelden Kaçan (Arduino)", "Uno gerçek derlenmiş yazılımla HC-SR04'ü okur, iki TB6612 kanalıyla motorları sürer. Kodu Kod sayfasında değiştirip yeniden yükleyin.", "İleri", "I.Cube",
                () => VehicleTemplates.ObstacleAvoider(PartLibrary.Default), "assembly"),
            new ExampleProject("quadcopter", "Drone: Mikro Quadcopter", "1S LiPo, fırçalı uçuş kontrolcüsü (PID) ve dört 8520 motor. Boşluk ile kurun, W/S/A/D ve oklarla uçurun.", "İleri", "I.Cube",
                () => VehicleTemplates.MicroQuadcopter(PartLibrary.Default), "assembly")
        };
    }
}
