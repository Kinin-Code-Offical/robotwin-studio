using System;
using System.Collections.Generic;
using RobotTwin.CoreSim.Analog.Devices;

namespace RobotTwin.CoreSim.Design
{
    /// <summary>
    /// Wireless and USB catalogue entries used by the world's radio medium
    /// (Sandbox/Radio): a game controller, a PC with a USB cable, a Wi-Fi router, a BLE
    /// beacon, a TV-style IR remote and the TSOP38238 IR receiver; plus the DRV8833
    /// dual H-bridge used by the gamepad car example. Controllers, the PC, the router,
    /// the beacon and the remote have no pins: they act through the radio medium / the
    /// USB plug, not through cables.
    /// </summary>
    public static class WirelessParts
    {
        public const string Category = "Kablosuz & USB";

        public const string GamepadId = "gamepad-wireless";
        public const string UsbHostId = "usb-host";
        public const string RouterId = "wifi-router";

        /// <summary>[netsrv] A server on the world's internet: MQTT broker, HTTP server, NTP, its name in the gateway's DNS.</summary>
        public const string NetServerId = "net-server";
        public const string BeaconId = "ble-beacon";
        public const string IrRemoteId = "ir-remote";
        public const string IrReceiverId = "ir-receiver";
        public const string Drv8833Id = "drv8833";

        /// <summary>[spp] An HC-05 style Bluetooth serial module (Sandbox/Radio/BtSerialModule.cs).</summary>
        public const string Hc05Id = "hc-05";

        public static void Register(PartLibrary lib)
        {
            if (lib == null) throw new ArgumentNullException(nameof(lib));

            var pad = Part(lib, GamepadId, "Kablosuz Kumanda", "RC",
                "Bluetooth oyun kumandası: dünyadaki bir ESP32 ile eşleşir (Bluepad32 API'si). Girişi bilgisayara bağlı gerçek kumandadan (DualSense / DualShock 4 / Xbox) veya ekrandaki sanal kumandadan gelir.",
                new ParameterDefinition("model", "Model", "DualSense (PS5)", "", new[] { "DualSense (PS5)", "DualShock 4 (PS4)", "Xbox Wireless" }),
                new ParameterDefinition("source", "Giriş kaynağı", "otomatik", "", new[] { "otomatik", "sanal", "dualsense", "xinput" }),
                new ParameterDefinition("pairedWith", "Eşli ESP32 (nesne)", "", ""),
                new ParameterDefinition("power", "Açık", "true", "", new[] { "true", "false" }),
                new ParameterDefinition("txpower", "Verici gücü", "4", "dBm"));
            Preset(lib, "dualsense", "DualSense Kablosuz Kumanda (PS5)", pad.Id, "Bluetooth Classic HID; ESP32 + Bluepad32 ile eşleşir", "model=DualSense (PS5)");
            Preset(lib, "dualshock4", "DualShock 4 Kablosuz Kumanda (PS4)", pad.Id, "Bluetooth Classic HID; ESP32 + Bluepad32 ile eşleşir", "model=DualShock 4 (PS4)");
            Preset(lib, "xbox-pad", "Xbox Kablosuz Kumanda", pad.Id, "Bluetooth (BLE HID); ESP32 + Bluepad32 ile eşleşir", "model=Xbox Wireless");

            var pc = Part(lib, UsbHostId, "Bilgisayar (USB)", "PC",
                "Bilgisayar ve USB kablosu: hedef karta takıldığında VBUS 5 V verir ve kartın UART'ını seri monitöre bağlar; çıkarınca güç ve seri bağlantı kesilir.",
                new ParameterDefinition("target", "Takılı kart (nesne)", "", ""),
                new ParameterDefinition("part", "Kart içindeki parça", "", ""),
                new ParameterDefinition("plugged", "USB takılı", "true", "", new[] { "true", "false" }));
            Preset(lib, "usb-pc", "Bilgisayar + USB kablosu", pc.Id, "Karta USB ile güç ve seri monitör bağlantısı");

            var router = Part(lib, RouterId, "Wi-Fi Modem / Erişim Noktası", "AP",
                "2.4 GHz Wi-Fi erişim noktası: ESP32'ler WiFi.begin(ssid, şifre) ile bağlanır, aynı ağdaki kartlar UDP/TCP ile haberleşir.",
                new ParameterDefinition("ssid", "Ağ adı (SSID)", "RoboTwin-Ev", ""),
                new ParameterDefinition("password", "Şifre", "12345678", ""),
                new ParameterDefinition("channel", "Kanal", "6", "", new[] { "1", "6", "11" }),
                new ParameterDefinition("txpower", "Verici gücü", "20", "dBm"));
            Preset(lib, "wifi-router", "Wi-Fi Modem (2.4 GHz)", router.Id, "Erişim noktası; SSID ve şifre ayarlanabilir");

            var server = Part(lib, NetServerId, "İnternet Sunucusu (MQTT, HTTP, NTP)", "SRV",
                "Dünyanın internetindeki bir sunucu, modemin arkasında: MQTT aracısı (1883; QoS 0–2, saklanan iletiler, + ve # jokerleri), HTTP sunucusu (80: GET, POST, /time) ve NTP (123, dünyanın saati). " +
                "Modemin DNS'i adını (ya da 'tüm adlar' açıkken her adı, internet gibi) bu sunucunun adresine çözer: broker.hivemq.com, pool.ntp.org gibi adlar çalışır. Kartlar iki modda da modemin ağından erişir; bir ESP32'nin kendi erişim noktasının internete çıkışı yoktur.",
                new ParameterDefinition("ip", "Adres", "10.0.0.1", ""),
                new ParameterDefinition("hostname", "Ad (DNS)", "sunucu.robotwin", ""),
                new ParameterDefinition("any_name", "Tüm adlar bu sunucuya", "açık", "", new[] { "açık", "kapalı" }),
                new ParameterDefinition("mqtt", "MQTT aracısı (1883)", "açık", "", new[] { "açık", "kapalı" }),
                new ParameterDefinition("http", "HTTP sunucusu (80)", "açık", "", new[] { "açık", "kapalı" }),
                new ParameterDefinition("http_body", "HTTP yanıtı (GET)", "Merhaba RobotWin", ""),
                new ParameterDefinition("ntp", "NTP (123)", "açık", "", new[] { "açık", "kapalı" }),
                new ParameterDefinition("tls", "TLS (MQTT 8883, HTTPS 443)", "açık", "", new[] { "açık", "kapalı" }),
                new ParameterDefinition("latency", "Gecikme (tek yön)", "10m", "s"));
            Preset(lib, "net-server", "İnternet Sunucusu", server.Id, "MQTT aracısı, HTTP sunucusu, NTP; DNS ile her ad");

            var beacon = Part(lib, BeaconId, "BLE İşaretçi (Beacon)", "BT",
                "Bluetooth Low Energy reklam yayını yapan küçük etiket; ESP32 BLEScan ile ad ve RSSI'sini görür.",
                new ParameterDefinition("name", "Yayın adı", "RW-Beacon", ""),
                new ParameterDefinition("interval", "Yayın aralığı", "100m", "s"),
                new ParameterDefinition("txpower", "Verici gücü", "0", "dBm"));
            Preset(lib, "ble-beacon", "BLE Beacon Etiketi", beacon.Id, "BLE reklam yayını (iBeacon tarzı)");

            var remote = Part(lib, IrRemoteId, "IR Kumanda (TV tipi)", "IR",
                "38 kHz kızılötesi NEC kumanda (Arduino setlerindeki 21 tuşlu kumanda kodları). Ön ucu +X yönüne bakar; görüş hattı gerekir.",
                new ParameterDefinition("address", "NEC adresi", "0x00", ""),
                new ParameterDefinition("range", "Menzil", "8", "m"));
            Preset(lib, "ir-remote-nec", "IR Kumanda (NEC, 21 tuş)", remote.Id, "38 kHz NEC kodları, görüş hattı");

            // ---------------------------------------------------------------- [spp] HC-05 Bluetooth serial module
            var hc05 = new PartDefinition
            {
                Id = Hc05Id,
                Name = "HC-05 Bluetooth Seri Modül",
                Category = Category,
                RefPrefix = "BT",
                Symbol = SymbolKind.Module,
                Footprint = "HDR-1x6-ZS-040",   // the breakout's 1×6 header at 2.54 mm, its board beside it
                ValueKey = "name",
                Description = "Bluetooth Classic seri port modülü (SPP): VCC 3,6–6 V (kart üstü 3,3 V regülatör), mantık 3,3 V. RXD'ye gelen baytlar " +
                              "bağlı cihaza gider, ondan gelenler TXD'den çıkar; STATE bağlıyken HIGH. Köle olarak adıyla görünür; ana olarak bağlı " +
                              "adrese (CMODE 0) ya da bulduğu ilk köleye (CMODE 1) kendisi bağlanır. EN/KEY açılışta HIGH ise AT komut kipi: 38400 baud, " +
                              "komutlar CR LF ile biter (AT+NAME, AT+UART, AT+ROLE, AT+PSWD, AT+CMODE, AT+BIND, AT+ADDR?, AT+INQ, AT+LINK…); " +
                              "ayarlar flash'ta kalır. Varsayılan 9600 baud 8N1, PIN 1234.",
                Build = c =>
                {
                    int vcc = c.Pin("VCC"), gnd = c.Pin("GND"), v33 = c.Internal("V33");
                    // the board's 3.3 V regulator, and what the module draws behind it (about 35 mA while it waits, as measured)
                    // [modul-giris] a real one, out of VCC: it was a source of its own, and a module nobody fed held its lines at 3.3 V
                    c.Add(new LinearRegulator(c.Sub("LDO"), vcc, gnd, v33, 3.3)
                    {
                        Dropout = 0.28, RatedCurrent = 0.15, CurrentLimit = 0.35, ShutdownTempC = 170, MaxInputVoltage = 16, ThermalResistance = 250, QuiescentCurrent = 0.1e-3, ChipPackage = "SOT23-5", PassesBack = true
                    });
                    c.Add(new Resistor(c.Sub("ISUPPLY"), v33, gnd, 3.3 / Math.Max(1e-4, c.Num("isupply", 0.035))));
                    c.Add(new DigitalPin(c.Sub("VSENSE"), vcc, vcc, gnd) { Mode = PinMode.Input });
                    c.Add(new DigitalPin(c.Sub("RXD"), c.Pin("RXD"), v33, gnd) { Mode = PinMode.Input, AbsoluteMaxCurrent = 0.1, Protection = PinProtection.Bc417 });
                    c.Add(new Resistor(c.Sub("RRXD"), c.Pin("RXD"), v33, 47e3));   // the line idles high
                    c.Add(new DigitalPin(c.Sub("TXD"), c.Pin("TXD"), v33, gnd) { Mode = PinMode.Input, DriveResistance = 100, Protection = PinProtection.Bc417 });
                    c.Add(new DigitalPin(c.Sub("STATE"), c.Pin("STATE"), v33, gnd) { Mode = PinMode.Input, DriveResistance = 300, Protection = PinProtection.Bc417 });
                    c.Add(new DigitalPin(c.Sub("EN"), c.Pin("EN"), v33, gnd) { Mode = PinMode.Input, Protection = PinProtection.Bc417 });
                }
            };
            hc05.Parameters.Add(new ParameterDefinition("name", "Bluetooth adı", "HC-05", ""));
            hc05.Parameters.Add(new ParameterDefinition("baud", "Baud hızı", "9600", "", new[] { "4800", "9600", "19200", "38400", "57600", "115200", "230400", "460800", "921600", "1382400" }));
            hc05.Parameters.Add(new ParameterDefinition("format", "Çerçeve", "8N1", "", new[] { "8N1", "8N2", "8E1", "8E2", "8O1", "8O2" }));
            hc05.Parameters.Add(new ParameterDefinition("role", "Rol (0 köle, 1 ana)", "0", "", new[] { "0", "1" }));
            hc05.Parameters.Add(new ParameterDefinition("pin", "Eşleşme PIN'i", "1234", ""));
            hc05.Parameters.Add(new ParameterDefinition("cmode", "Ana: bağlanma (0 bağlı adres, 1 herhangi)", "1", "", new[] { "0", "1" }));
            hc05.Parameters.Add(new ParameterDefinition("bind", "Ana: bağlı adres (NAP:UAP:LAP)", "", ""));
            hc05.Parameters.Add(new ParameterDefinition("isupply", "Besleme akımı", "0.035", "A"));
            string[] hcPins = { "STATE", "RXD", "TXD", "GND", "VCC", "EN" };
            for (int k = 0; k < hcPins.Length; k++) hc05.Pins.Add(new PinDefinition(hcPins[k], (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), -4, -5 + 2 * k));
            hc05.HalfWidth = 4;
            hc05.HalfHeight = 6;
            lib.Add(hc05);
            Preset(lib, "hc-05", "HC-05 Bluetooth Seri Modül", hc05.Id, "SPP köle, 9600 baud, ad HC-05");
            Preset(lib, "hc-06", "HC-06 Bluetooth Seri Modül", hc05.Id, "SPP köle, 9600 baud, ad HC-06", "name=HC-06");

            var tsop = new PartDefinition
            {
                Id = IrReceiverId,
                Name = "IR Alıcı (38 kHz)",
                Category = Category,
                RefPrefix = "U",
                Symbol = SymbolKind.Module,
                Footprint = "TO92",
                ValueKey = "model",
                Description = "TSOP38238 tipi demodülatörlü IR alıcı: 38 kHz taşıyıcı görürken OUT LOW, yoksa HIGH (dahili 30 kΩ pull-up). Merceği +X yönüne bakar.",
                Build = c =>
                {
                    int vs = c.Pin("VS"), gnd = c.Pin("GND");
                    c.Add(new Resistor(c.Sub("ISUPPLY"), vs, gnd, 5.0 / Math.Max(1e-5, c.Num("isupply", 0.35e-3))));
                    var output = c.Add(new DigitalPin(c.Sub("OUT"), c.Pin("OUT"), vs, gnd)
                    {
                        PullupResistance = 30e3,
                        DriveResistance = 60.0,
                        AbsoluteMaxCurrent = 0.01
                    });
                    output.Mode = PinMode.InputPullup;
                }
            };
            tsop.Parameters.Add(new ParameterDefinition("model", "Model", "TSOP38238", ""));
            tsop.Parameters.Add(new ParameterDefinition("isupply", "Besleme akımı", "0.35m", "A"));
            tsop.Pins.Add(new PinDefinition("OUT", "1", -4, -2));
            tsop.Pins.Add(new PinDefinition("GND", "2", -4, 0));
            tsop.Pins.Add(new PinDefinition("VS", "3", -4, 2));
            tsop.HalfWidth = 3;
            tsop.HalfHeight = 3;
            lib.Add(tsop);
            Preset(lib, "tsop38238", "TSOP38238 IR Alıcı", tsop.Id, "38 kHz IR alıcı modülü, OUT aktif LOW");

            var drv = new PartDefinition
            {
                Id = Drv8833Id,
                Name = "DRV8833 Çift H-Köprü Motor Sürücü",
                Category = StandardParts.Electromechanical,
                RefPrefix = "U",
                Symbol = SymbolKind.Module,
                Footprint = "HDR-1x10-DRV8833",
                ValueKey = "model",
                Description = "İki kanal H-köprü: xIN1 HIGH + xIN2 LOW = ileri, tersi = geri, ikisi LOW = boşta (serbest döner), ikisi HIGH = fren. Bir girişte PWM, öteki LOW = hızlı sönüm; öteki HIGH = yavaş sönüm.",
                Build = c =>
                {
                    int vm = c.Pin("VM"), gnd = c.Pin("GND");
                    double r = c.Num("rds", 0.36), imax = c.Num("imax", 1.5), logic = c.Num("logic", 2);   // [surucu-mantik] V(IH) 2 V
                    // [bridge] each output a half bridge that follows its own input and its pair's (coast, drive, brake), the
                    // channel's HS + LS resistance split between the two outputs; 1 MΩ holds a coasting output's level
                    // [surucu-koruma] too much current turns one H-bridge off for 1.35 ms, 160 °C the chip (TI's sheet, SLVSAR1E)
                    double trip = c.Num("iocp", 3.3), hot = c.Num("tsd", 160);
                    var halves = new List<AveragedPwmDriver>();
                    foreach (var (input, output, pair) in new[] { ("AIN1", "AOUT1", "AIN2"), ("AIN2", "AOUT2", "AIN1"), ("BIN1", "BOUT1", "BIN2"), ("BIN2", "BOUT2", "BIN1") })
                    {
                        var d = c.Add(new AveragedPwmDriver(c.Sub(output), vm, c.Pin(output), gnd) { Resistance = r / 2, CurrentRating = imax, MaxSupply = c.Num("vmax", 10.8), ResistanceTempCo = 0.0019, TransitionTime = 340e-9, OverCurrentTrip = trip, ShutdownTempC = hot, ShutdownHysteresis = 45 });   // [anahtarlama-kaybi] tR 180 + tF 160 ns
                        halves.Add(d);
                        d.ControlNode = c.Pin(input);
                        d.PartnerNode = c.Pin(pair);
                        d.Conduction = 0;
                        d.LogicHigh = logic;
                        c.Add(new Resistor(c.Sub("R" + input), c.Pin(input), gnd, 100e3));
                        c.Add(new Resistor(c.Sub("Z" + output), c.Pin(output), gnd, 1e6));
                    }

                    var chip = halves.ToArray();
                    // [tek-yonga] its carrier's own test (Pololu 2130, still air): 1.2–1.3 A in each motor for as long as wanted, 1.5 A for about a minute
                    AveragedPwmDriver.OnOneDie(chip, 88, 0.42);
                    chip[0].Bridge = chip[1].Bridge = new[] { chip[0], chip[1] };
                    chip[2].Bridge = chip[3].Bridge = new[] { chip[2], chip[3] };
                    c.Add(new Resistor(c.Sub("IQ"), vm, gnd, 10.0 / 1.6e-3));
                }
            };
            drv.Parameters.Add(new ParameterDefinition("model", "Model", "DRV8833", ""));
            drv.Parameters.Add(new ParameterDefinition("rds", "Köprü direnci (HS+LS)", "0.36", "Ω"));
            drv.Parameters.Add(new ParameterDefinition("imax", "Sürekli akım / kanal", "1.5", "A"));
            drv.Parameters.Add(new ParameterDefinition("vmax", "En yüksek motor beslemesi", "10.8", "V"));
            drv.Parameters.Add(new ParameterDefinition("logic", "Lojik seviye", "2", "V"));
            drv.Parameters.Add(new ParameterDefinition("iocp", "Aşırı akımda kapanma", "3.3", "A"));
            drv.Parameters.Add(new ParameterDefinition("tsd", "Isıl kapanma", "160", "°C"));
            string[] pins = { "VM", "GND", "AIN1", "AIN2", "BIN1", "BIN2", "AOUT1", "AOUT2", "BOUT1", "BOUT2" };
            for (int k = 0; k < pins.Length; k++) drv.Pins.Add(new PinDefinition(pins[k], (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), k < 6 ? -6 : 6, k < 6 ? -5 + 2 * k : -3 + 2 * (k - 6)));
            drv.HalfWidth = 5;
            drv.HalfHeight = 6;
            lib.Add(drv);
            Preset(lib, "drv8833", "DRV8833 Çift Motor Sürücü", drv.Id, "2 × 1.5 A H-köprü, 2.7–10.8 V, PWM girişli", string.Empty, StandardParts.Electromechanical);
        }

        /// <summary>Board parameter usb = "cable": VBUS comes from a world USB cable (see Sandbox/Radio/WorldUsb).</summary>
        public static bool UsbFromCable(PartBuildContext c) => string.Equals(c.Text("usb").Trim(), "cable", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The board's USB 5 V source; returns the VBUS node. With usb = "cable" the source
        /// sits behind a switch ("USBSW") that the world's USB plug opens and closes at run
        /// time (initial state from the "usbplugged" parameter); otherwise it is the fixed source.
        /// [usb-portu] It is a computer's port, good for <paramref name="rated"/> amperes (0: the board's own fuse tells of more), or a charger.
        /// </summary>
        public static int UsbSupply(PartBuildContext c, int gnd, double seriesResistance, double rated = 0.5, bool charger = false)
        {
            VoltageSource Source(int plus) => charger
                ? new VoltageSource(c.Sub("USB"), plus, gnd, 5.0) { SeriesResistance = seriesResistance }
                : new UsbPort(c.Sub("USB"), plus, gnd) { SeriesResistance = seriesResistance, RatedCurrent = rated };

            int usb = c.Internal("usb");
            if (!UsbFromCable(c))
            {
                c.Add(Source(usb));
                return usb;
            }

            int host = c.Internal("vbus");
            c.Add(Source(host));
            c.Add(new Switch(c.Sub("USBSW"), host, usb, c.Flag("usbplugged")) { OnResistance = 0.05 });
            return usb;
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
                Description = description
            };
            part.Parameters.AddRange(parameters);
            part.HalfWidth = 3;
            part.HalfHeight = 2;
            lib.Add(part);
            return part;
        }

        private static void Preset(PartLibrary lib, string id, string name, string partId, string description, string parameters = "", string? category = null)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string pair in parameters.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq > 0) map[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1).Trim();
            }

            lib.AddPreset(new PartPreset(id, name, partId, category ?? Category, description, map));
        }
    }
}
