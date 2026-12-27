using System;
using System.Collections.Generic;
using System.Linq;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// [arm] Industrial robot cell equipment: robot arms with their controller I/O, end
    /// effectors (parallel gripper, vacuum cup), belt conveyor with photo-eye and part feeder,
    /// safety light curtain, pallets, fence panels and robot pedestals. Arms, conveyors and light
    /// curtains have real digital I/O (cables to boards or to each other); the rest are purely
    /// mechanical. Their motion and physics live in Sandbox/WorldPhysics.Machines.cs.
    /// </summary>
    public static class CellParts
    {
        public const string Category = "Robot Hücresi";

        public const string ArmId = "robot-arm";
        public const string GripperId = "gripper-parallel";
        public const string VacuumId = "vacuum-cup";
        public const string ConveyorId = "conveyor";
        public const string CurtainId = "light-curtain";
        public const string PalletId = "pallet";
        public const string FenceId = "fence-panel";
        public const string PedestalId = "robot-pedestal";
        public const string ModbusIoId = "modbus-io";
        public const string PhotoId = "photo-sensor";
        public const string LimitId = "limit-switch";

        /// <summary>[d9-6] The emergency stop, the safety relay and the guard door switch.</summary>
        public const string EstopId = "estop";
        public const string SafetyRelayId = "safety-relay";
        public const string DoorSwitchId = "door-switch";
        public const string CylinderId = "pneumatic-cylinder";
        public const string PlcId = "plc";

        /// <summary>[pneu] A compressor with its air tank and pressure switch: the supply cylinders can draw from.</summary>
        public const string CompressorId = "compressor";

        /// <summary>[hydr] A double-acting hydraulic cylinder with its 4/3 solenoid valve (closed centre).</summary>
        public const string HydraulicCylinderId = "hydraulic-cylinder";

        /// <summary>[hydr] A hydraulic power unit: tank, motor, fixed-displacement pump, relief valve.</summary>
        public const string HydraulicUnitId = "hydraulic-unit";

        /// <summary>[pneu] The cylinder's valve: one coil and a spring, or two coils and no spring (it stays where it was sent).</summary>
        public const string ValveSingle = "tek bobin", ValveDouble = "çift bobin";

        /// <summary>[d9-8] A cylinder's action: double-acting (5/2 valve) or single-acting with a return spring (3/2 valve).</summary>
        public const string ActionDouble = "çift etkili", ActionSingle = "tek etkili (yaylı)";

        /// <summary>[d9-8] A rack-and-pinion rotary actuator: the cylinder's air turning a table.</summary>
        public const string RotaryId = "rotary-actuator";

        /// <summary>[pneu] What makes a vacuum tool's vacuum: an electric pump, or an ejector (venturi) run on compressed air.</summary>
        public const string VacuumPump = "pompa", VacuumEjector = "ejektör";

        /// <summary>[plc] The PLC's programming languages: its program is in "program" (ST), "ladder" (LD, as JSON) or "fbd" (FBD, as JSON).</summary>
        public const string PlcStructuredText = "Yapısal Metin", PlcLadder = "Merdiven", PlcFbd = "FBD";

        /// <summary>[opcua-sec] The PLC server's security: none, Basic256Sha256 signed (or signed and encrypted), encrypted only.</summary>
        public const string OpcUaSecurityNone = "yok", OpcUaSecuritySign = "imza", OpcUaSecurityEncrypt = "imza ve şifre";

        /// <summary>[opcua-sec] Which client certificates it accepts: those in pki/trusted, or any (a closed test network).</summary>
        public const string OpcUaClientsTrusted = "güvenilenler", OpcUaClientsAll = "hepsi";

        /// <summary>[plc] The PLC's inputs and outputs, in %IX0.0… / %QX0.0… order.</summary>
        public static readonly string[] PlcInputs = { "I0", "I1", "I2", "I3", "I4", "I5", "I6", "I7" };
        public static readonly string[] PlcOutputs = { "Q0", "Q1", "Q2", "Q3", "Q4", "Q5", "Q6", "Q7" };

        /// <summary>[plc] The program a new PLC starts with: a lamp, a flasher and a pusher station's steps.</summary>
        public const string PlcExample =
            "(* Örnek: I0'a basılıyken Q0 yanar, Q1 saniyede bir yanıp söner.\n" +
            "   I1 parça var, I2 silindir ileride, I3 silindir geride: Q2 silindiri sürer. *)\n" +
            "VAR\n" +
            "    Dugme AT %IX0.0 : BOOL;\n" +
            "    Parca AT %IX0.1 : BOOL;\n" +
            "    Ileride AT %IX0.2 : BOOL;\n" +
            "    Geride AT %IX0.3 : BOOL;\n" +
            "    Lamba AT %QX0.0 : BOOL;\n" +
            "    Flas AT %QX0.1 : BOOL;\n" +
            "    Itici AT %QX0.2 : BOOL;\n" +
            "    T1 : TON;\n" +
            "    Adim : INT := 0;\n" +
            "    Sayi AT %MW0 : INT;\n" +
            "END_VAR\n" +
            "\n" +
            "Lamba := Dugme;\n" +
            "T1(IN := NOT T1.Q, PT := T#500ms);\n" +
            "IF T1.Q THEN Flas := NOT Flas; END_IF\n" +
            "\n" +
            "CASE Adim OF\n" +
            "    0:  IF Parca AND Geride THEN Adim := 10; END_IF\n" +
            "    10: Itici := TRUE;\n" +
            "        IF Ileride THEN Adim := 20; END_IF\n" +
            "    20: Itici := FALSE;\n" +
            "        IF Geride THEN Sayi := Sayi + 1; Adim := 0; END_IF\n" +
            "END_CASE\n";

        /// <summary>A photoelectric sensor's ways of seeing and its output's sense.</summary>
        public const string PhotoDiffuse = "difüz", PhotoRetro = "reflektörlü", PhotoThrough = "karşılıklı", PhotoOnPresent = "cisim varken", PhotoOnAbsent = "cisim yokken";

        /// <summary>Digital inputs and outputs of the arm controller, in pin order.</summary>
        public static readonly string[] ArmInputs = { "DI1", "DI2", "DI3", "DI4", "START", "STOP", "SAFE" };
        public static readonly string[] ArmOutputs = { "DO1", "DO2", "DO3", "DO4", "BUSY", "FAULT" };

        /// <summary>[modbus] The remote I/O module's inputs and outputs, in coil / discrete input order.</summary>
        public static readonly string[] ModbusInputs = { "DI1", "DI2", "DI3", "DI4", "DI5", "DI6", "DI7", "DI8" };
        public static readonly string[] ModbusOutputs = { "DO1", "DO2", "DO3", "DO4", "DO5", "DO6", "DO7", "DO8" };

        /// <summary>[modbus] Its 0–10 V analog inputs (input registers 1–4) and outputs (holding registers 1–2), in millivolts at 12 bits.</summary>
        public static readonly string[] ModbusAnalogInputs = { "AI1", "AI2", "AI3", "AI4" };
        public static readonly string[] ModbusAnalogOutputs = { "AO1", "AO2" };

        public static bool IsCellPart(string? partId) =>
            partId == ArmId || partId == GripperId || partId == VacuumId || partId == ConveyorId || partId == CurtainId ||
            partId == PalletId || partId == FenceId || partId == PedestalId || partId == ModbusIoId || partId == PhotoId || partId == LimitId || partId == CylinderId || partId == PlcId ||
            partId == EstopId || partId == SafetyRelayId || partId == DoorSwitchId || partId == RotaryId ||
            partId == CompressorId || partId == HydraulicCylinderId || partId == HydraulicUnitId;

        public static bool IsTool(string? partId) => partId == GripperId || partId == VacuumId;

        public static void Register(PartLibrary lib)
        {
            if (lib == null) throw new ArgumentNullException(nameof(lib));

            // ---------------------------------------------------------------- robot arm + controller
            var arm = Part(lib, ArmId, "Robot Kol (kontrolörlü)", "ROB",
                "Seri robot kol ve kontrolörü: eksen sınırları, hız/ivme ve tork değerleri gerçekçi; ileri/ters kinematik, eksen (MOVEJ) ve doğrusal (MOVEL) hareket, öğretme paneli programı. " +
                "G/Ç: DI1–DI4 genel giriş, START yükselen kenarda programı başlatır, STOP yüksekken duraklatır, SAFE bağlıysa güvenlik devresidir (düşükse kontrollü durur). DO1–DO4 genel çıkış, BUSY program çalışırken, FAULT arızada yüksek.",
                new ParameterDefinition("model", "Model", "RW6-850", "", new[] { "RW6-850", "RWS-500", "RWD-6" }),
                new ParameterDefinition("q0", "Başlangıç eksenleri", "", "°/mm"),
                new ParameterDefinition("autostart", "Açılışta programı başlat", "false", "", new[] { "true", "false" }),
                new ParameterDefinition("loop", "Programı döngüde çalıştır", "true", "", new[] { "true", "false" }),
                new ParameterDefinition("profile", "Hız profili", "S-eğrisi", "", new[] { "S-eğrisi", "trapez" }),
                new ParameterDefinition("override", "Hız ayarı", "100", "%"),
                new ParameterDefinition("safety_restart", "Güvenlik sonrası", "elle", "", new[] { "elle", "otomatik" }),
                new ParameterDefinition("pathcheck", "Yolda çarpışma denetimi", "uyar", "", new[] { "uyar", "durdur", "kapalı" }),
                new ParameterDefinition("io_v", "G/Ç gerilimi", "5", "V", new[] { "5", "24" }));
            arm.Build = c => BuildIo(c, ArmInputs, ArmOutputs);
            AddPins(arm, ArmInputs, ArmOutputs);
            Preset(lib, "arm-rw6-850", "6 Eksenli Endüstriyel Kol (5 kg · 850 mm)", ArmId, "Küresel bilekli 6 eksen; J1 370°/s … J6 1000°/s, ±0.03 mm", "model=RW6-850");
            Preset(lib, "arm-rws-500", "SCARA Robot (3 kg · 500 mm)", ArmId, "4 eksen, 150 mm Z stroku, hızlı al-bırak için", "model=RWS-500");
            Preset(lib, "arm-rwd-6", "Masaüstü 6 Eksen Servo Kol", ArmId, "Metal dişli servolar, 150 g yük, eğitim/hobi", "model=RWD-6");

            // ---------------------------------------------------------------- end effectors
            var gripper = Part(lib, GripperId, "Paralel Tutucu (2 parmak)", "EOAT",
                "Elektrikli paralel tutucu: robot flanşına takılır, parmaklar kuvvet sınırlı kapanır. Parça sürtünmeyle tutulur: ağır ya da kaygan parça kayar.",
                new ParameterDefinition("stroke", "Strok (toplam)", "60", "mm"),
                new ParameterDefinition("force", "Kavrama kuvveti (parmak başı)", "80", "N"),
                new ParameterDefinition("speed", "Kapanma hızı", "60", "mm/s"),
                new ParameterDefinition("pad", "Parmak yüzeyi", "kauçuk", "", new[] { "kauçuk", "alüminyum" }));
            Preset(lib, "gripper-2f-60", "Paralel Tutucu · 60 mm strok, 80 N", GripperId, "Kauçuk pedli iki parmak, kuvvet sınırlı");
            var vacuum = Part(lib, VacuumId, "Vakum Vantuz", "EOAT",
                "Körüklü vakum vantuzu: düz bir yüzeye oturup sızdırmazlık sağlanınca tutar; tutma kuvveti = vakum × vantuz alanı. Eğik/kenar temasta tutmaz. " +
                "Vakumu bir pompa ya da basınçlı havayla çalışan bir ejektör (venturi) üretir: ejektörün vakumu besleme basıncıyla yükselir (tam vakum için ~4,5 bar) ve açıkken kompresörün tankından hava çeker.",
                new ParameterDefinition("diameter", "Vantuz çapı", "50", "mm"),
                new ParameterDefinition("vacuum", "Vakum seviyesi", "65", "kPa"),
                new ParameterDefinition("cups", "Vantuz sayısı", "1", "", new[] { "1", "2", "4" }),
                new ParameterDefinition("generator", "Vakum üreteci", VacuumPump, "", new[] { VacuumPump, VacuumEjector }),
                new ParameterDefinition("air", "Hava kaynağı", ""),
                new ParameterDefinition("ejector_flow", "Ejektörün hava tüketimi (6 bar)", "40", "NL/dk"),
                new ParameterDefinition("ejector_vacuum", "Ejektörün en yüksek vakumu", "85", "kPa"));
            Preset(lib, "vacuum-cup-50-ejector", "Vakum Vantuz · Ø50 mm, ejektörlü", VacuumId, "Basınçlı havayla venturi vakum, 85 kPa'ya kadar", "generator=" + VacuumEjector);
            Preset(lib, "vacuum-cup-50", "Vakum Vantuz · Ø50 mm, −65 kPa", VacuumId, "Tek vantuz, ~100 N tutma (yaklaşık)");
            Preset(lib, "vacuum-cup-4x40", "Vakum Tutucu · 4 × Ø40 mm", VacuumId, "Kutu/plaka taşımak için dört vantuzlu plaka", "diameter=40;cups=4");

            // ---------------------------------------------------------------- conveyor
            var conveyor = Part(lib, ConveyorId, "Bantlı Konveyör", "CV",
                "Motorlu kauçuk bant: üstündeki parçaları sürtünmeyle taşır. Bant sonunda dayama ve fotosel (SENSOR yüksek = parça var), isteğe bağlı parça besleyici. RUN bağlıysa bant sadece RUN yüksekken döner.",
                new ParameterDefinition("length", "Boy", "1.6", "m"),
                new ParameterDefinition("width", "Bant genişliği", "0.30", "m"),
                new ParameterDefinition("height", "Bant yüksekliği", "0.60", "m"),
                new ParameterDefinition("speed", "Bant hızı", "0.20", "m/s"),
                new ParameterDefinition("running", "Çalışıyor", "true", "", new[] { "true", "false" }),
                new ParameterDefinition("stopper", "Sonunda dayama", "true", "", new[] { "true", "false" }),
                new ParameterDefinition("feed", "Parça besleyici", "yok", "", new[] { "yok", "kutu" }),
                new ParameterDefinition("feed_period", "Besleme aralığı", "6", "s"),
                new ParameterDefinition("box", "Kutu ölçüsü (mm)", "160x120x100", ""),
                new ParameterDefinition("box_mass", "Kutu kütlesi", "0.8", "kg"),
                // [d9-11] an opening in both side guides (a reject gate): where along the belt from its middle (+ toward the end
                // stop) and how wide; a pusher beside it puts a part off the belt through it
                new ParameterDefinition("opening", "Kılavuzdaki açıklık (ortadan, sona doğru +)", "0", "m"),
                new ParameterDefinition("opening_w", "Açıklığın genişliği", "0", "m"),
                new ParameterDefinition("io_v", "G/Ç gerilimi", "5", "V", new[] { "5", "24" }));
            conveyor.Build = c => BuildIo(c, new[] { "RUN" }, new[] { "SENSOR" });
            AddPins(conveyor, new[] { "RUN" }, new[] { "SENSOR" });
            Preset(lib, "conveyor-1600", "Bantlı Konveyör · 1.6 m, 0.2 m/s", ConveyorId, "Fotoselli, dayamalı, isteğe bağlı kutu besleyici");
            Preset(lib, "conveyor-feed", "Konveyör + Kutu Besleyici", ConveyorId, "Her 6 s'de bir 160×120×100 mm kutu", "feed=kutu");

            // ---------------------------------------------------------------- safety light curtain
            var curtain = Part(lib, CurtainId, "Güvenlik Işık Perdesi", "LC",
                "İki direk arasında kızılötesi ışın perdesi (tip 4 benzeri). Bir ışın kesilince OSSD düşük olur; robotun SAFE girişine bağlayın. Bağlı değilse aynı dünyadaki kollar perdeyi doğrudan izler.",
                new ParameterDefinition("width", "Koruma genişliği", "0.9", "m"),
                new ParameterDefinition("height", "Koruma yüksekliği", "1.2", "m"),
                new ParameterDefinition("beams", "Işın sayısı", "12", ""),
                new ParameterDefinition("io_v", "G/Ç gerilimi", "5", "V", new[] { "5", "24" }));
            curtain.Build = c => BuildIo(c, Array.Empty<string>(), new[] { "OSSD" });
            AddPins(curtain, Array.Empty<string>(), new[] { "OSSD" });
            Preset(lib, "light-curtain-900", "Güvenlik Işık Perdesi · 0.9 × 1.2 m", CurtainId, "12 ışın, OSSD çıkışı");

            // ---------------------------------------------------------------- [modbus] remote I/O on Modbus TCP
            var modbus = Part(lib, ModbusIoId, "Modbus Uzak G/Ç Modülü", "IO",
                "8 sayısal giriş, 8 sayısal çıkış; dünya çalışırken bir Modbus TCP sunucusudur, PLC, HMI ya da SCADA programı gerçek modül gibi bağlanır. " +
                "Bobin 0–7 → DO1–DO8 (yazılır), ayrık giriş 0–7 ← DI1–DI8 (okunur); giriş yazmacı 0 girişlerin, tutma yazmacı 0 çıkışların bit sözcüğüdür. " +
                "Dört 0–10 V analog giriş (AI1–AI4 → giriş yazmacı 1–4) ve iki 0–10 V analog çıkış (tutma yazmacı 1–2 → AO1–AO2), milivolt olarak, 12 bit. " +
                "Veri yolu RTU iken aynı tablo 5 V TTL seri başlıktan (RX, TX) Modbus RTU ile sunulur: bir mikrodenetleyici kablo üzerinden usta olur.",
                new ParameterDefinition("unit", "Birim kimliği", "1", ""),
                new ParameterDefinition("bus", "Veri yolu", "tcp", "", new[] { "tcp", "rtu" }),
                new ParameterDefinition("port", "TCP portu", "5020", ""),
                new ParameterDefinition("bind", "Dinlenen adres", "127.0.0.1", "", new[] { "127.0.0.1", "0.0.0.0" }),
                new ParameterDefinition("baud", "RTU baud hızı", "9600", "", new[] { "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200" }),
                new ParameterDefinition("format", "RTU çerçevesi", "8E1", "", new[] { "8E1", "8O1", "8N2", "8N1" }),
                new ParameterDefinition("io_v", "G/Ç gerilimi", "24", "V", new[] { "5", "24" }));
            modbus.Build = c =>
            {
                BuildIo(c, ModbusInputs, ModbusOutputs);
                // [rtu] the TTL serial header on its own 5 V logic supply
                int gnd = c.Pin("GND"), vlog = c.Internal("VLOG");
                c.Add(new VoltageSource(c.Sub("VLOG"), vlog, gnd, new DcWaveform(5)) { SeriesResistance = 0.05 });
                c.Add(new DigitalPin(c.Sub("RX"), c.Pin("RX"), vlog, gnd) { Mode = PinMode.Input });
                c.Add(new Resistor(c.Sub("RRX"), c.Pin("RX"), vlog, 10e3));   // the line idles high when nothing drives it
                c.Add(new DigitalPin(c.Sub("TX"), c.Pin("TX"), vlog, gnd) { Mode = PinMode.OutputHigh, DriveResistance = 50 });

                // [modbus] analog: 100 kΩ inputs measured against GND; outputs from a 24 V analog supply, 10 V into a kilohm and 24 mA into a short
                int vana = c.Internal("VANA");
                c.Add(new VoltageSource(c.Sub("VANA"), vana, gnd, new DcWaveform(24)) { SeriesResistance = 0.1 });
                foreach (var ai in ModbusAnalogInputs)
                {
                    c.Add(new DigitalPin(c.Sub(ai), c.Pin(ai), vana, gnd) { Mode = PinMode.Input, AbsoluteMaxCurrent = 1.0 });
                    c.Add(new Resistor(c.Sub("R" + ai), c.Pin(ai), gnd, 100e3));
                }

                foreach (var ao in ModbusAnalogOutputs)
                    c.Add(new ControlledSource(c.Sub(ao), c.Pin(ao), vana, gnd, false) { Level = 0, OutputResistance = 10, SupplyCurrent = 1e-3, CurrentLimit = 0.024 });
            };
            AddPins(modbus, ModbusInputs, ModbusOutputs);
            modbus.Pins.Remove(modbus.Pins.First(p => p.Name == "GND"));
            modbus.Pins.Add(new PinDefinition("GND", "17", 0, 22));   // [sembol-govde] under the analog rows
            modbus.Pins.Add(new PinDefinition("RX", "19", -2, 22));
            modbus.Pins.Add(new PinDefinition("TX", "20", 2, 22));
            for (int i = 0; i < ModbusAnalogInputs.Length; i++) modbus.Pins.Add(new PinDefinition(ModbusAnalogInputs[i], (21 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), -6, 12 + i * 2));
            for (int i = 0; i < ModbusAnalogOutputs.Length; i++) modbus.Pins.Add(new PinDefinition(ModbusAnalogOutputs[i], (25 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), 6, 12 + i * 2));
            modbus.HalfHeight = 20;
            Preset(lib, "modbus-io-8di8do", "Modbus TCP Uzak G/Ç · 8 DI / 8 DO", ModbusIoId, "DIN raya takılır; PLC ve SCADA için port 5020");
            Preset(lib, "modbus-rtu-io-8di8do", "Modbus RTU Uzak G/Ç · 8 DI / 8 DO", ModbusIoId, "5 V TTL seri (RX/TX), 9600 baud 8E1, adres 1", "bus=rtu");

            // ---------------------------------------------------------------- photoelectric sensor and limit switch
            var photo = Part(lib, PhotoId, "Fotoelektrik Sensör", "PE",
                "Önündeki cismi ışıkla algılar (merceği +X yönüne bakar). Difüz: cisimden yansıyan ışığı görür; menzil beyaz kart içindir, koyu cisimde kısalır " +
                "(yansıyan ışık uzaklığın karesiyle azalır: siyah kauçuk yaklaşık üçte bir menzilde görülür). Reflektörlü ve karşılıklı: ışın menzil uzaklığındaki reflektöre " +
                "ya da alıcıya gider, araya giren her cisim keser. OUT seçilen durumda yüksek olur ve tepki süresi kadar gecikir.",
                new ParameterDefinition("mode", "Algılama", PhotoDiffuse, "", new[] { PhotoDiffuse, PhotoRetro, PhotoThrough }),
                new ParameterDefinition("range", "Menzil", "0.3", "m"),
                new ParameterDefinition("logic", "Çıkış açık", PhotoOnPresent, "", new[] { PhotoOnPresent, PhotoOnAbsent }),
                new ParameterDefinition("response", "Tepki süresi", "1", "ms"),
                new ParameterDefinition("io_v", "G/Ç gerilimi", "24", "V", new[] { "5", "24" }));
            photo.Build = c => BuildIo(c, Array.Empty<string>(), new[] { "OUT" });
            AddPins(photo, Array.Empty<string>(), new[] { "OUT" });
            Preset(lib, "photo-diffuse-300", "Fotoelektrik Sensör · difüz 300 mm", PhotoId, "Cisimden yansımalı, beyaz kartta 300 mm");
            Preset(lib, "photo-retro-3000", "Fotoelektrik Sensör · reflektörlü 3 m", PhotoId, "Işın reflektöre gider, araya giren cisim keser", "mode=" + PhotoRetro + ";range=3");
            var limit = Part(lib, LimitId, "Sınır Anahtarı (makaralı kol)", "LS",
                "Makaralı kollu mekanik anahtar (makara +X yönünde): bir cisim makarayı ön stroktan fazla bastırınca C–NO kapanır, C–NC açılır; yarım milimetre geri " +
                "gelince bırakır. Kontaklar devrede gerçek anahtardır: PLC girişine, röleye ya da doğrudan motor devresine bağlanır.",
                new ParameterDefinition("pretravel", "Ön strok", "2", "mm"),
                new ParameterDefinition("reach", "Makara erişimi", "25", "mm"),
                new ParameterDefinition("bounce", "Kontak sıçraması", "1", "ms"),
                new ParameterDefinition("icontact", "Kontak akımı", "10", "A"));
            limit.Build = c =>
            {
                int common = c.Pin("C");
                c.Add(new Switch(c.Sub("NO"), common, c.Pin("NO")) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 10) });
                c.Add(new Switch(c.Sub("NC"), common, c.Pin("NC"), closed: true) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 10) });
            };
            limit.Pins.Add(new PinDefinition("C", "1", -6, 0));
            limit.Pins.Add(new PinDefinition("NO", "2", 6, -2));
            limit.Pins.Add(new PinDefinition("NC", "3", 6, 2));
            limit.HalfHeight = 4;
            Preset(lib, "limit-switch-roller", "Sınır Anahtarı · makaralı kol", LimitId, "1 NO + 1 NC, 2 mm ön strok");

            // ---------------------------------------------------------------- [d9-6] emergency stop, safety relay, guard door switch
            var estop = Part(lib, EstopId, "Acil Durdurma Butonu", "S",
                "Kırmızı mantar başlıklı, kilitlenen acil durdurma butonu (IEC 60947-5-5), iki NC kontaklı (11–12, 21–22): basılınca iki kontak da " +
                "zorla açılır ve öyle kalır, çevirince bırakılır. Emniyet rölesinin iki kanalına bağlanır. Dünyada tıklayınca basılır, yeniden tıklayınca bırakılır.",
                new ParameterDefinition("pressed", "Basılı", "false", "", new[] { "false", "true" }),
                new ParameterDefinition("bounce", "Kontak sıçraması", "1", "ms"),
                new ParameterDefinition("icontact", "Kontak akımı", "10", "A"));
            estop.Build = c =>
            {
                bool pressed = c.Flag("pressed");
                c.Add(new Switch(c.Sub("NC1"), c.Pin("11"), c.Pin("12"), closed: !pressed) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 10) });
                c.Add(new Switch(c.Sub("NC2"), c.Pin("21"), c.Pin("22"), closed: !pressed) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 10) });
            };
            estop.Symbol = SymbolKind.Switch;
            estop.Pins.Add(new PinDefinition("11", "1", -6, -2));
            estop.Pins.Add(new PinDefinition("12", "2", 6, -2));
            estop.Pins.Add(new PinDefinition("21", "3", -6, 2));
            estop.Pins.Add(new PinDefinition("22", "4", 6, 2));
            Preset(lib, "estop-40", "Acil Durdurma Butonu · Ø40 mm, 2 NC", EstopId, "Kilitli mantar başlık, çevirerek bırakılır");

            var relay = Part(lib, SafetyRelayId, "Emniyet Rölesi (iki kanallı)", "K",
                "Acil durdurma ve koruma kapısı için iki kanallı emniyet rölesi (kategori 4, PL e). A1/A2 24 V besleme; S11–S12 ve S21–S22 iki kanal " +
                "(acil durdurmanın ya da kapı anahtarının NC kontakları), S33–S34 denetimli reset: emniyet kontakları 13–14 ve 23–24 iki kanal kapalıyken reset " +
                "butonu bırakılınca kapanır, takılı kalmış buton makineyi yeniden başlatmaz. Bir kanal açılınca 20 ms içinde açılır; 31–32 PLC'nin okuduğu " +
                "yardımcı NC kontaktır. İki kanal 0,5 s'den uzun ayrı kalırsa (kaynamış ya da kopmuş kontak) kilitlenir, ikisi de açılınca sıfırlanır.",
                new ParameterDefinition("supply", "Anma beslemesi", "24", "V"),
                new ParameterDefinition("simultaneity", "Kanalların eşzamanlılık süresi", "0.5", "s"),
                new ParameterDefinition("release", "Bırakma süresi", "20", "ms"),
                new ParameterDefinition("bounce", "Kontak sıçraması", "1", "ms"),
                new ParameterDefinition("icontact", "Kontak akımı", "5", "A"));
            relay.Build = c =>
            {
                var k13 = c.Add(new Switch(c.Sub("13"), c.Pin("13"), c.Pin("14")) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 5) });
                var k23 = c.Add(new Switch(c.Sub("23"), c.Pin("23"), c.Pin("24")) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 5) });
                var k31 = c.Add(new Switch(c.Sub("31"), c.Pin("31"), c.Pin("32"), closed: true) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 5) });
                c.Add(new SafetyRelay(c.RefDes, c.Pin("A1"), c.Pin("A2"), c.Pin("S11"), c.Pin("S12"), c.Pin("S21"), c.Pin("S22"), c.Pin("S33"), c.Pin("S34"), k13, k23, k31)
                {
                    RatedVoltage = Math.Max(5, c.Num("supply", 24)),
                    SimultaneityTime = Math.Max(0.01, c.Num("simultaneity", 0.5)),
                    ReleaseTime = Math.Max(0.001, c.Num("release", 20) / 1000)
                });
            };
            string[] left = { "A1", "S11", "S12", "S21", "S22", "S33", "S34", "A2" }, right = { "13", "14", "23", "24", "31", "32" };
            for (int k = 0; k < left.Length; k++) relay.Pins.Add(new PinDefinition(left[k], (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), -6, -7 + 2 * k));
            for (int k = 0; k < right.Length; k++) relay.Pins.Add(new PinDefinition(right[k], (left.Length + k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 6, -5 + 2 * k));
            relay.HalfHeight = 8;
            Preset(lib, "safety-relay-24", "Emniyet Rölesi · 24 V, 2 NO + 1 NC", SafetyRelayId, "İki kanallı, denetimli reset, kategori 4");

            var door = Part(lib, DoorSwitchId, "Koruma Kapısı Emniyet Anahtarı (dilli)", "SQ",
                "Kapıya takılan dil anahtarın başına girince iki NC kanal (CH1: 11–12, CH2: 21–22) kapanır; kapı açılıp dil çıkınca zorla açılır (pozitif açma, " +
                "IEC 60947-5-1). Başı +X yönüne bakar: o yönde erişim içindeki bir cisim (kapının dili) girmiş sayılır. Emniyet rölesinin iki kanalına bağlanır.",
                new ParameterDefinition("reach", "Dilin girdiği derinlik", "12", "mm"),
                new ParameterDefinition("pretravel", "Kapanması için dilin girmesi", "8", "mm"),
                new ParameterDefinition("bounce", "Kontak sıçraması", "1", "ms"),
                new ParameterDefinition("icontact", "Kontak akımı", "10", "A"));
            door.Build = c =>
            {
                c.Add(new Switch(c.Sub("CH1"), c.Pin("11"), c.Pin("12")) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 10) });
                c.Add(new Switch(c.Sub("CH2"), c.Pin("21"), c.Pin("22")) { BounceTime = c.Num("bounce", 1) / 1000, RatedCurrent = c.Num("icontact", 10) });
            };
            door.Pins.Add(new PinDefinition("11", "1", -6, -2));
            door.Pins.Add(new PinDefinition("12", "2", 6, -2));
            door.Pins.Add(new PinDefinition("21", "3", -6, 2));
            door.Pins.Add(new PinDefinition("22", "4", 6, 2));
            Preset(lib, "door-switch-tongue", "Koruma Kapısı Anahtarı · dilli, 2 NC", DoorSwitchId, "Pozitif açmalı, iki kanal");

            // ---------------------------------------------------------------- [pneu] pneumatic cylinder with its valve
            var cylinder = Part(lib, CylinderId, "Pnömatik Silindir (5/2 valfli)", "CYL",
                "Çift etkili silindir ve üstündeki tek bobinli 5/2 valf (mil +X yönünde çıkar): SOL bobini enerjilenince piston ileri, bırakılınca geri gider. " +
                "İki hazne ayrı hava kütleleri olarak çözülür: valften ISO 6358 akışı, dolarken ısınan, genleşirken soğuyan hava; kuvvet basınç × alan, contalar sürtünür. " +
                "EXT ve RET uç konumlardaki manyetik sensörlerin çıkışlarıdır. Hız ayarı egzozu kısar (çıkış kısmalı hız kontrolü). Bobin devrede gerçek bir yüktür. " +
                "Çift bobinli valfte SOL ileri, SOL2 geri gönderir; ikisi de bırakılınca valf son konumunda kalır. Hava kaynağına bir kompresörün adı yazılırsa besleme onun tankından gelir (regülatör en çok besleme basıncını verir).",
                new ParameterDefinition("bore", "Piston çapı", "20", "mm", new[] { "12", "16", "20", "25", "32", "40", "50", "63" }),
                new ParameterDefinition("stroke", "Strok", "100", "mm"),
                new ParameterDefinition("rod", "Mil çapı", "8", "mm"),
                new ParameterDefinition("supply", "Besleme basıncı", "6", "bar"),
                new ParameterDefinition("flow", "Valf ve hortum akışı (C)", "0.4", "L/(s·bar)"),
                new ParameterDefinition("speed", "Hız ayarı (egzoz kısma)", "100", "%"),
                new ParameterDefinition("coil_v", "Bobin gerilimi", "24", "V", new[] { "12", "24" }),
                new ParameterDefinition("coil_w", "Bobin gücü", "1", "W"),
                // [d9-11] a push plate on the rod's end (width × height, 10 mm steel): a part is pushed squarely, not spun on a corner
                new ParameterDefinition("plate", "İtme plakası (genişlik × yükseklik)", "0x0", "mm"),
                new ParameterDefinition("action", "Etki", ActionDouble, "", new[] { ActionDouble, ActionSingle }),
                new ParameterDefinition("valve", "Valf", ValveSingle, "", new[] { ValveSingle, ValveDouble }) { ShownWhen = ("action", ActionDouble) },
                // [d9-8] a single-acting cylinder's return spring: its force retracted and at full stroke (0 = the catalogue's, 6 % and 12 % of the full force)
                new ParameterDefinition("spring0", "Yay kuvveti (geride)", "0", "N") { ShownWhen = ("action", ActionSingle) },
                new ParameterDefinition("spring1", "Yay kuvveti (ileride)", "0", "N") { ShownWhen = ("action", ActionSingle) },
                new ParameterDefinition("air", "Hava kaynağı", ""),
                new ParameterDefinition("io_v", "Sensör gerilimi", "24", "V", new[] { "5", "24" }));
            Action<PartBuildContext> cylinderBuild = c =>
            {
                BuildIo(c, Array.Empty<string>(), new[] { "EXT", "RET" });
                double volts = c.Num("coil_v", 24), watts = Math.Max(0.1, c.Num("coil_w", 1));
                c.Add(ValveCoil.Of(c.Sub("COIL"), c.Pin("SOL"), c.Pin("GND"), volts, watts));   // [valf-bobini]
                // [pneu] the second coil of a double-solenoid valve; on a single-coil valve the pin goes nowhere
                bool two = c.Text("valve") == ValveDouble;
                c.Add(two ? ValveCoil.Of(c.Sub("COIL2"), c.Pin("SOL2"), c.Pin("GND"), volts, watts) : new Resistor(c.Sub("COIL2"), c.Pin("SOL2"), c.Pin("GND"), 10e6));
            };
            cylinder.Build = cylinderBuild;
            AddPins(cylinder, new[] { "SOL", "SOL2" }, new[] { "EXT", "RET" });

            // ---------------------------------------------------------------- [d9-8] rack-and-pinion rotary actuator
            var rotary = Part(lib, RotaryId, "Pnömatik Döner Aktüatör (kremayer-pinyon)", "RA",
                "Kremayer-pinyonlu çift etkili döner aktüatör ve üstündeki 5/2 valf: SOL enerjilenince tabla +Z ekseni çevresinde açısı kadar döner, bırakılınca " +
                "geri döner. Silindirle aynı hava modeli: pistonun yolu pinyonun yarıçapı × açı, tork basınç × alan × yarıçap (Ø32 ve 8 mm pinyonla 6 barda 3,9 N·m). " +
                "EXT ve RET uç konumların sensörleridir; tablaya bir parça bağlanabilir.",
                new ParameterDefinition("bore", "Piston çapı", "32", "mm", new[] { "16", "20", "25", "32", "40", "50" }),
                new ParameterDefinition("angle", "Dönme açısı", "90", "°", new[] { "90", "180" }),
                new ParameterDefinition("pinion", "Pinyon yarıçapı", "8", "mm"),
                new ParameterDefinition("supply", "Besleme basıncı", "6", "bar"),
                new ParameterDefinition("flow", "Valf ve hortum akışı (C)", "0.4", "L/(s·bar)"),
                new ParameterDefinition("speed", "Hız ayarı (egzoz kısma)", "100", "%"),
                new ParameterDefinition("coil_v", "Bobin gerilimi", "24", "V", new[] { "12", "24" }),
                new ParameterDefinition("coil_w", "Bobin gücü", "1", "W"),
                new ParameterDefinition("valve", "Valf", ValveSingle, "", new[] { ValveSingle, ValveDouble }),
                new ParameterDefinition("air", "Hava kaynağı", ""),
                new ParameterDefinition("io_v", "Sensör gerilimi", "24", "V", new[] { "5", "24" }));
            rotary.Build = cylinderBuild;
            AddPins(rotary, new[] { "SOL", "SOL2" }, new[] { "EXT", "RET" });
            Preset(lib, "rotary-actuator-90", "Döner Aktüatör · Ø32, 90°", RotaryId, "Kremayer-pinyon, 6 barda 3,9 N·m, uç sensörleri");
            Preset(lib, "rotary-actuator-180", "Döner Aktüatör · Ø32, 180°", RotaryId, "Kremayer-pinyon, 6 barda 3,9 N·m, uç sensörleri", "angle=180");
            // ---------------------------------------------------------------- [plc] a PLC running Structured Text
            var plc = Part(lib, PlcId, "PLC (IEC 61131-3)", "PLC",
                "8 sayısal giriş (I0–I7 → %IX0.0–%IX0.7), 8 sayısal çıkış (Q0–Q7 ← %QX0.0–%QX0.7). Programı Yapısal Metin'dir (ST): BOOL, INT, REAL, TIME; " +
                "TON, TOF, TP, R_TRIG, F_TRIG, CTU, CTD, CTUD, SR, RS; IF, CASE (istasyon adımları), FOR, WHILE, REPEAT. Her çevrim süresinde girişleri okur, " +
                "programı bir kez çalıştırır, çıkışları yazar. Derlenmeyen program ya da çalışırken hata (sıfıra bölme, bitmeyen döngü) PLC'yi STOP'a alır, çıkışlar düşer.",
                new ParameterDefinition("language", "Dil", PlcStructuredText, "", new[] { PlcStructuredText, PlcLadder, PlcFbd }),
                new ParameterDefinition("cycle", "Çevrim süresi", "10", "ms"),
                new ParameterDefinition("step_var", "Adım değişkeni", "Adim", ""),
                new ParameterDefinition("io_v", "G/Ç gerilimi", "24", "V", new[] { "5", "24" }),
                new ParameterDefinition("modbus", "Modbus TCP sunucusu", "kapalı", "", new[] { "kapalı", "açık" }),
                new ParameterDefinition("modbus_port", "Modbus TCP portu", "5021", "") { ShownWhen = ("modbus", "açık") },
                new ParameterDefinition("opcua", "OPC UA sunucusu", "kapalı", "", new[] { "kapalı", "açık" }),
                new ParameterDefinition("opcua_port", "OPC UA portu", "4840", "") { ShownWhen = ("opcua", "açık") },
                // [opcua-sec] Basic256Sha256: the server's certificate is made once and kept (pki/own); clients' in pki/trusted
                new ParameterDefinition("opcua_security", "OPC UA güvenliği", OpcUaSecurityNone, "", new[] { OpcUaSecurityNone, OpcUaSecuritySign, OpcUaSecurityEncrypt }) { ShownWhen = ("opcua", "açık") },
                new ParameterDefinition("opcua_users", "OPC UA kullanıcıları (ad:parola, ad:parola:okur)", "", "") { ShownWhen = ("opcua", "açık") },
                new ParameterDefinition("opcua_clients", "Kabul edilen istemciler", OpcUaClientsTrusted, "", new[] { OpcUaClientsTrusted, OpcUaClientsAll }) { ShownWhen = ("opcua", "açık") },
                new ParameterDefinition("bind", "Dinlenen adres", "127.0.0.1", "", new[] { "127.0.0.1", "0.0.0.0" }));
            plc.Build = c => BuildIo(c, PlcInputs, PlcOutputs);
            AddPins(plc, PlcInputs, PlcOutputs);
            Preset(lib, "plc-st-8di8do", "PLC · 8 DI / 8 DO", PlcId, "Örnek programla gelir: lamba, flaşör, itici istasyonu");

            Preset(lib, "cylinder-20x100", "Pnömatik Silindir · Ø20 × 100 mm", CylinderId, "Tek bobinli 5/2 valf, 6 bar, uç sensörleri");
            Preset(lib, "cylinder-single-20x50", "Tek Etkili Silindir · Ø20 × 50 mm, yaylı", CylinderId, "3/2 valf, yay dönüşlü, 6 bar, uç sensörleri",
                "action=" + ActionSingle + ";stroke=50");
            Preset(lib, "cylinder-32x200", "Pnömatik Silindir · Ø32 × 200 mm", CylinderId, "Tek bobinli 5/2 valf, 6 bar, uç sensörleri", "bore=32;stroke=200;rod=12;flow=0.9");
            Preset(lib, "cylinder-20x100-bistable", "Pnömatik Silindir · Ø20 × 100 mm, çift bobinli", CylinderId, "Çift bobinli 5/2 valf (hafızalı), 6 bar, uç sensörleri", "valve=" + ValveDouble);

            // ---------------------------------------------------------------- [pneu] compressor and air tank
            var compressor = Part(lib, CompressorId, "Kompresör ve Hava Tankı", "KMP",
                "Pistonlu kompresör, tankı ve basınç anahtarı: tank basıncı alt sınıra düşünce motor çalışır, üst sınırda durur. " +
                "Hava kaynağı olarak bu kompresörün adını yazan silindirler tanktan çeker: çok hava çekilirse basınç düşer, silindirler yavaşlar ve zayıflar. " +
                "RUN motor çalışırken, PS tank basıncı alt sınırın üstündeyken yüksektir. Tank havası oda sıcaklığında tutulur (izotermal).",
                new ParameterDefinition("tank", "Tank hacmi", "24", "L", new[] { "6", "24", "50", "100" }),
                new ParameterDefinition("fad", "Serbest hava verimi", "60", "L/dk"),
                new ParameterDefinition("on", "Çalışma basıncı (alt)", "6", "bar"),
                new ParameterDefinition("off", "Durma basıncı (üst)", "8", "bar"),
                new ParameterDefinition("start", "Başlangıç basıncı", "8", "bar"),
                new ParameterDefinition("motor_w", "Motor gücü", "750", "W"),
                new ParameterDefinition("supply_v", "Motor besleme gerilimi", "230", "V", new[] { "12", "24", "230", "400" }),
                new ParameterDefinition("io_v", "Sinyal gerilimi", "24", "V", new[] { "5", "24" }));
            compressor.Build = c =>
            {
                BuildIo(c, Array.Empty<string>(), new[] { "RUN", "PS" });
                BuildMotorSupply(c);
            };
            AddPins(compressor, Array.Empty<string>(), new[] { "RUN", "PS" });
            AddSupplyPins(compressor);
            Preset(lib, "compressor-24l", "Kompresör · 24 L tank, 60 L/dk", CompressorId, "6–8 bar basınç anahtarı, 750 W");
            Preset(lib, "compressor-6l", "Kompresör · 6 L tank, 30 L/dk (sessiz)", CompressorId, "6–8 bar, küçük tank: sık devreye girer", "tank=6;fad=30;motor_w=250");

            // ---------------------------------------------------------------- [hydr] hydraulic cylinder with its 4/3 valve
            var hcyl = Part(lib, HydraulicCylinderId, "Hidrolik Silindir (4/3 valfli)", "HCYL",
                "Çift etkili hidrolik silindir ve üstündeki 4/3 yön valfi (kapalı orta konum, yaylı merkezleme; mil +X yönünde çıkar): SOLA bobini enerjilenince basınç ön hazneye gider, piston ileri; " +
                "SOLB enerjilenince arka hazneye, piston geri; ikisi de bırakılınca kanallar kapanır, sıkışan yağ mili olduğu yerde tutar. " +
                "Hız valfin iki kenarındaki akıştan (Q = Kv √Δp, giren ve çıkan kenar) ve yükten gelir; kuvvet basınç × alandır, yük yağın veremeyeceği kadarsa silindir durur. " +
                "Hidrolik üniteye bir ünitenin adı yazılırsa besleme onun pompasından gelir: pompanın debisi yetmezse hat basıncı düşer, silindirler yavaşlar. EXT ve RET uç konum sensörleridir; bobinler devrede gerçek yüktür (10 W: 24 V'ta 0,42 A, 0,5 A'lik bir çıkış sürer; daha güçlü bobine röle gerekir).",
                new ParameterDefinition("bore", "Piston çapı", "40", "mm", new[] { "25", "32", "40", "50", "63", "80", "100" }),
                new ParameterDefinition("rod", "Mil çapı", "22", "mm"),
                new ParameterDefinition("stroke", "Strok", "200", "mm"),
                new ParameterDefinition("flow", "Valf anma debisi (kenar başına 10 bar düşümde)", "20", "L/dk"),
                new ParameterDefinition("unit", "Hidrolik ünite", ""),
                new ParameterDefinition("supply", "Sabit besleme basıncı (ünite yokken)", "100", "bar"),
                new ParameterDefinition("coil_v", "Bobin gerilimi", "24", "V", new[] { "12", "24" }),
                new ParameterDefinition("coil_w", "Bobin gücü", "10", "W"),
                new ParameterDefinition("io_v", "Sensör gerilimi", "24", "V", new[] { "5", "24" }));
            hcyl.Build = c =>
            {
                BuildIo(c, Array.Empty<string>(), new[] { "EXT", "RET" });
                double volts = c.Num("coil_v", 24), watts = Math.Max(0.1, c.Num("coil_w", 10));
                c.Add(ValveCoil.Of(c.Sub("COILA"), c.Pin("SOLA"), c.Pin("GND"), volts, watts));   // [valf-bobini]
                c.Add(ValveCoil.Of(c.Sub("COILB"), c.Pin("SOLB"), c.Pin("GND"), volts, watts));
            };
            AddPins(hcyl, new[] { "SOLA", "SOLB" }, new[] { "EXT", "RET" });
            Preset(lib, "hydraulic-cylinder-40x200", "Hidrolik Silindir · Ø40/22 × 200 mm", HydraulicCylinderId, "4/3 valf (kapalı orta), 20 L/dk, uç sensörleri");
            Preset(lib, "hydraulic-cylinder-63x400", "Hidrolik Silindir · Ø63/36 × 400 mm", HydraulicCylinderId, "4/3 valf (kapalı orta), 40 L/dk, uç sensörleri", "bore=63;rod=36;stroke=400;flow=40");

            // ---------------------------------------------------------------- [hydr] hydraulic power unit
            var hpu = Part(lib, HydraulicUnitId, "Hidrolik Ünite (pompa, tank, emniyet valfi)", "HPU",
                "Elektrik motoru, sabit deplasmanlı dişli pompa, yağ tankı ve basınç emniyet valfi. Pompa debisi deplasman × devirdir; hat basıncı, pompanın debisi silindirlerin çektiğine ve " +
                "emniyet valfinden tanka dönene eşit olduğu yerdedir: silindirler durunca debi emniyet valfinden döner, basınç valfin ayarına çıkar ve o güç yağı ısıtır. " +
                "Hidrolik ünite olarak bu ünitenin adını yazan silindirler ondan beslenir. RUN motor çalışırken, PS hat basıncı ayarın %80'inin üstündeyken yüksektir.",
                new ParameterDefinition("displacement", "Pompa deplasmanı", "8", "cm³/dev", new[] { "4", "8", "11", "16", "25" }),
                new ParameterDefinition("rpm", "Motor devri", "1450", "dev/dk", new[] { "960", "1450", "2900" }),
                new ParameterDefinition("relief", "Emniyet valfi ayarı", "100", "bar"),
                new ParameterDefinition("tank", "Yağ tankı", "20", "L", new[] { "10", "20", "40", "100" }),
                new ParameterDefinition("supply_v", "Motor besleme gerilimi", "230", "V", new[] { "24", "230", "400" }),
                new ParameterDefinition("io_v", "Sinyal gerilimi", "24", "V", new[] { "5", "24" }));
            hpu.Build = c =>
            {
                BuildIo(c, Array.Empty<string>(), new[] { "RUN", "PS" });
                BuildMotorSupply(c);
            };
            AddPins(hpu, Array.Empty<string>(), new[] { "RUN", "PS" });
            AddSupplyPins(hpu);
            Preset(lib, "hydraulic-unit-8cc", "Hidrolik Ünite · 8 cm³ pompa, 100 bar, 20 L", HydraulicUnitId, "1450 dev/dk: 10,8 L/dk");
            Preset(lib, "hydraulic-unit-16cc", "Hidrolik Ünite · 16 cm³ pompa, 160 bar, 40 L", HydraulicUnitId, "1450 dev/dk: 21,6 L/dk", "displacement=16;relief=160;tank=40");

            // ---------------------------------------------------------------- passive equipment
            var pallet = Part(lib, PalletId, "Euro palet", "PAL",   // not "Palet" (the editor's palette)
                "Ahşap palet: robotun yerleştirdiği parçaları taşır. Dolunca program PALETSONRAKI ile değiştirir.",
                new ParameterDefinition("size_x", "Boy", "0.8", "m"),
                new ParameterDefinition("size_y", "En", "0.6", "m"),
                new ParameterDefinition("height", "Yükseklik", "0.144", "m"));
            Preset(lib, "pallet-800x600", "Euro palet · 800 × 600 mm", PalletId, "Yarım palet, ahşap");
            Preset(lib, "pallet-1200x800", "Euro palet · 1200 × 800 mm", PalletId, "Standart ölçü, ahşap", "size_x=1.2;size_y=0.8");
            var fence = Part(lib, FenceId, "Güvenlik Çiti Paneli", "FN",
                "Tel örgü çit paneli ve direkleri: robot hücresini çevreler, gerçek engel olarak çarpışır.",
                new ParameterDefinition("width", "Genişlik", "1.0", "m"),
                new ParameterDefinition("height", "Yükseklik", "1.6", "m"));
            Preset(lib, "fence-1000", "Çit Paneli · 1.0 × 1.6 m", FenceId, "Sarı direkli tel örgü");
            Preset(lib, "fence-1500", "Çit Paneli · 1.5 × 1.6 m", FenceId, "Sarı direkli tel örgü", "width=1.5");
            var pedestal = Part(lib, PedestalId, "Robot Kaidesi", "PED",
                "Çelik robot kaidesi: kolu yükseltir, zemine ankrajlıdır.",
                new ParameterDefinition("height", "Yükseklik", "0.40", "m"),
                new ParameterDefinition("size", "Taban kenarı", "0.40", "m"));
            Preset(lib, "robot-pedestal-400", "Robot Kaidesi · 400 mm", PedestalId, "Çelik, ankrajlı");
        }

        private static PartDefinition Part(PartLibrary lib, string id, string name, string prefix, string description, params ParameterDefinition[] parameters)
        {
            var part = new PartDefinition
            {
                Id = id,
                Name = name,
                Category = Category,
                RefPrefix = prefix,
                Symbol = SymbolKind.Module,
                Footprint = string.Empty,
                ValueKey = "model",
                Description = description,
                HalfWidth = 4,
                HalfHeight = 4
            };
            part.Parameters.AddRange(parameters);
            lib.Add(part);
            return part;
        }

        /// <summary>
        /// [cf-akiskan-guc] A machine's motor supply: L and N at the top of its symbol. Wired, the machine's motor draws its
        /// power from them (and does not turn on a supply too weak to start it); left open, it runs as before, off an ideal
        /// supply of its own.
        /// </summary>
        public const string SupplyLine = "L", SupplyNeutral = "N";

        private static void AddSupplyPins(PartDefinition part)
        {
            int pad = part.Pins.Count + 1;
            part.Pins.Add(new PinDefinition(SupplyLine, pad.ToString(System.Globalization.CultureInfo.InvariantCulture), -2, -part.HalfHeight - 1));
            part.Pins.Add(new PinDefinition(SupplyNeutral, (pad + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 0, -part.HalfHeight - 1));   // clear of the first output's name
        }

        private static void BuildMotorSupply(PartBuildContext c) =>
            c.Add(new MotorLoad(c.Sub("MOTOR"), c.Pin(SupplyLine), c.Pin(SupplyNeutral), c.Num("supply_v", 230)));

        private static void AddPins(PartDefinition part, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs)
        {
            int pad = 1;
            for (int i = 0; i < inputs.Count; i++) part.Pins.Add(new PinDefinition(inputs[i], (pad++).ToString(System.Globalization.CultureInfo.InvariantCulture), -6, -6 + i * 2));
            for (int i = 0; i < outputs.Count; i++) part.Pins.Add(new PinDefinition(outputs[i], (pad++).ToString(System.Globalization.CultureInfo.InvariantCulture), 6, -6 + i * 2));
            // [sembol-govde] the body holds the pins of its two sides, GND stands below it (it was sized as if they were centred: the first
            // pins hung in the air above a small part, GND lay inside a tall one)
            part.HalfHeight = Math.Max(7, 2 * Math.Max(inputs.Count, outputs.Count) - 7);
            part.Pins.Add(new PinDefinition("GND", (pad++).ToString(System.Globalization.CultureInfo.InvariantCulture), 0, part.HalfHeight > 7 ? part.HalfHeight + 2 : 8));
        }

        private static void Preset(PartLibrary lib, string id, string name, string partId, string description, string parameters = "")
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string pair in parameters.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) map[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1).Trim();
            }

            lib.AddPreset(new PartPreset(id, name, partId, Category, description, map));
        }

        /// <summary>
        /// Controller I/O: an internal I/O supply (5 V or 24 V), sinking inputs (10 kΩ load,
        /// Schmitt trigger at 30/60 % of the I/O supply), and outputs that only give at 24 V ([pnp-cikis]) and drive both ways at 5 V.
        /// </summary>
        private static void BuildIo(PartBuildContext c, IReadOnlyList<string> inputs, IReadOnlyList<string> outputs)
        {
            int gnd = c.Pin("GND");
            int vio = c.Internal("VIO");
            double v = c.Num("io_v", 5);
            c.Add(new VoltageSource(c.Sub("VIO"), vio, gnd, new DcWaveform(v <= 0 ? 5 : v)) { SeriesResistance = 0.05 });
            foreach (var name in inputs)
            {
                int pin = c.Pin(name);
                c.Add(new DigitalPin(c.Sub(name), pin, vio, gnd) { Mode = PinMode.Input, AbsoluteMaxCurrent = 1.0 });
                c.Add(new Resistor(c.Sub("R" + name), pin, gnd, 10e3));
            }

            foreach (var name in outputs)
            {
                // [hydr] a 0.5 A PNP transistor output: about half a volt lost at its full current (it was 50 Ω, which could not
                // pull in any valve coil above a few watts); a big coil needs a relay
                var output = c.Add(new DigitalPin(c.Sub(name), c.Pin(name), vio, gnd) { Mode = PinMode.OutputLow, DriveResistance = 1, AbsoluteMaxCurrent = 0.5 });
                if (v < 10) continue;
                output.HighSide = new HighSide();
                output.ChipPackage = "POWERSSO36";
            }
        }

        // ------------------------------------------------------------------ helpers for world code

        /// <summary>Reads a numeric parameter ("1.6", "0,2") with a fallback.</summary>
        public static double Num(IReadOnlyDictionary<string, string> p, string key, double fallback)
        {
            if (!p.TryGetValue(key, out var s) || string.IsNullOrWhiteSpace(s)) return fallback;
            return SiValue.Parse(s.Replace(',', '.'), fallback);
        }

        public static bool Flag(IReadOnlyDictionary<string, string> p, string key, bool fallback)
        {
            if (!p.TryGetValue(key, out var s) || string.IsNullOrWhiteSpace(s)) return fallback;
            s = s.Trim().ToLowerInvariant();
            return s == "true" || s == "1" || s == "evet" || s == "açık" || s == "on";
        }

        /// <summary>"160x120x100" (mm) → metres.</summary>
        public static (double X, double Y, double Z) Size3(IReadOnlyDictionary<string, string> p, string key, (double, double, double) fallback)
        {
            if (!p.TryGetValue(key, out var s) || string.IsNullOrWhiteSpace(s)) return fallback;
            var parts = s.ToLowerInvariant().Replace('×', 'x').Split('x');
            if (parts.Length != 3) return fallback;
            var r = new double[3];
            for (int i = 0; i < 3; i++)
            {
                if (!double.TryParse(parts[i].Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r[i]) || r[i] <= 0) return fallback;
            }

            return (r[0] / 1000, r[1] / 1000, r[2] / 1000);
        }

        /// <summary>Approximate shipping masses (kg) of the cell parts (for the world's mass estimate).</summary>
        public static double? MassOf(string partId, IReadOnlyDictionary<string, string> p) => partId switch
        {
            ArmId => (p.TryGetValue("model", out var m) ? m : "") switch
            {
                "RWS-500" => 17.0,
                "RWD-6" => 0.65,
                _ => 31.0
            },
            GripperId => 0.9,
            VacuumId => 0.35,
            ConveyorId => 25 * Num(p, "length", 1.6),
            CurtainId => 4.0,
            PalletId => 25 * Num(p, "size_x", 0.8) * Num(p, "size_y", 0.6) / 0.96,
            FenceId => 12 * Num(p, "width", 1.0),
            PedestalId => 60.0,
            ModbusIoId => 0.2,
            PhotoId => 0.06,
            LimitId => 0.12,
            EstopId => 0.19,         // [guvenlik-agirlik] makers' net weights of an enclosed button, a 22.5 mm relay and a keyed plastic switch
            SafetyRelayId => 0.2,
            DoorSwitchId => 0.11,
            PlcId => 0.35,
            CylinderId => 0.25 + 2.5 * Num(p, "stroke", 100) / 1000 * Num(p, "bore", 20) / 20,
            CompressorId => 8 + 0.7 * Num(p, "tank", 24),   // pump, motor and a steel tank
            HydraulicCylinderId => 1.5 + 12 * Num(p, "stroke", 200) / 1000 * Math.Pow(Num(p, "bore", 40) / 40, 2),   // a steel barrel, thick-walled
            HydraulicUnitId => 15 + 1.1 * Num(p, "tank", 20),   // motor, pump, steel tank (and the oil in it)
            _ => null
        };
    }
}
