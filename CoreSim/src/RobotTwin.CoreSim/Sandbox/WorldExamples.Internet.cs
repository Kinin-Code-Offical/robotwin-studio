using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;

namespace RobotTwin.CoreSim.Sandbox
{
    public static partial class WorldExamples
    {
        /// <summary>
        /// [netsrv] Two ESP32s on the internet through a router: one posts a counter to the world's server every second and
        /// stamps it with the time it got by NTP, the other reads it back (its LED lit while it can) (HTTPClient, configTime; in
        /// both modes).
        /// </summary>
        public static WorldDocument InternetPair(PartLibrary lib)
        {
            var w = new WorldDocument
            {
                Title = "İnternete bağlı iki kart",
                Description = "Modem ve internet sunucusu: bir kart saniyede bir sayacı sunucuya gönderir (HTTP POST, NTP saatiyle), öbürü okur; okuyabildiği sürece LED'i yanar."
            };
            var table = w.AddBody("box", 0.7, 0.3, 0.018, new WorldPose(), "AHŞAP");   // the pose is its centre
            table.Name = "Masa";
            table.IsStatic = true;
            const double deck = 0.018;
            var router = w.AddComponent(lib, WirelessParts.RouterId, new WorldPose { X = -0.25, Y = 0.08, Z = deck });
            router.Name = "Modem";
            router.IsStatic = true;
            var server = w.AddComponent(lib, WirelessParts.NetServerId, new WorldPose { X = 0.2, Y = 0.08, Z = deck });
            server.Name = "Sunucu";
            server.IsStatic = true;
            var sensor = w.AddComponent(lib, "esp32-devkit-v1", new WorldPose { X = -0.25, Y = -0.06, Z = OnPins(deck) });
            sensor.Name = "Sensör";
            sensor.Firmware = new FirmwareSource { FileName = "sensor.ino", Target = "esp32:esp32:esp32", Source = InternetSensorSketch };
            var panel = w.AddComponent(lib, "esp32-devkit-v1", new WorldPose { X = 0.15, Y = -0.06, Z = OnPins(deck) });
            panel.Name = "Panel";
            panel.Firmware = new FirmwareSource { FileName = "panel.ino", Target = "esp32:esp32:esp32", Source = InternetPanelSketch };
            foreach (var o in new[] { sensor, panel }) w.Joints.Add(new WorldJoint { Id = w.NextId("J"), ObjectA = o.Id, ObjectB = table.Id });
            return w;
        }

        /// <summary>The posting board of <see cref="InternetPair"/>.</summary>
        public const string InternetSensorSketch = @"// İnternet: modeme bağlanır, saati NTP'den alır, saniyede bir sayacı sunucuya gönderir (HTTP POST).
#include <WiFi.h>
#include <HTTPClient.h>
#include <time.h>

int sayac = 0;

void setup() {
  Serial.begin(115200);
  WiFi.begin(""RoboTwin-Ev"", ""12345678"");
  while (WiFi.status() != WL_CONNECTED) delay(50);
  configTime(3 * 3600, 0, ""pool.ntp.org"");   // Türkiye saati
  struct tm t;
  while (!getLocalTime(&t, 1000)) Serial.println(""saat bekleniyor"");   // SNTP ilk isteğini birkaç saniye geciktirir
  Serial.println(""baglandi, saat ayarlandi"");
}

void loop() {
  sayac++;
  HTTPClient http;
  http.begin(""http://sunucu.robotwin/sayac"");
  int kod = http.POST(String(sayac));
  http.end();
  struct tm t;
  char saat[16] = ""--:--:--"";
  if (getLocalTime(&t, 0)) strftime(saat, sizeof saat, ""%H:%M:%S"", &t);
  Serial.printf(""%s gonderildi %d (HTTP %d)\n"", saat, sayac, kod);
  delay(1000);
}
";

        /// <summary>The reading board of <see cref="InternetPair"/>.</summary>
        public const string InternetPanelSketch = @"// İnternet: sunucudaki sayacı saniyede bir okur (HTTP GET); okuyabildiği sürece LED yanar.
#include <WiFi.h>
#include <HTTPClient.h>

const int LED = 2;

void setup() {
  Serial.begin(115200);
  pinMode(LED, OUTPUT);
  WiFi.begin(""RoboTwin-Ev"", ""12345678"");
  while (WiFi.status() != WL_CONNECTED) delay(50);
  Serial.println(""baglandi"");
}

void loop() {
  HTTPClient http;
  http.begin(""http://sunucu.robotwin/sayac"");
  int kod = http.GET();
  String deger = http.getString();
  http.end();
  if (kod == 200) {
    int n = deger.toInt();
    digitalWrite(LED, n > 0 ? HIGH : LOW);
    Serial.printf(""okundu %d\n"", n);
  } else {
    digitalWrite(LED, LOW);
    Serial.printf(""okunamadi (HTTP %d)\n"", kod);
  }
  delay(1000);
}
";
    }
}
