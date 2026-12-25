using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using RobotTwin.CoreSim.Analog;
using RobotTwin.CoreSim.Analog.Devices;
using RobotTwin.CoreSim.Automation;
using RobotTwin.CoreSim.Design;
using RobotTwin.CoreSim.Formats;
using RobotTwin.CoreSim.Sandbox;

namespace RobotWin.Studio.Firmware
{
    /// <summary>
    /// [libs] Popular third-party Arduino libraries on the ESP32, in both modes: each library's own small sketch is built
    /// for the fast mode (MSVC against the HAL model) and for the real chip (Arduino-ESP32 with arduino-cli), then run for a
    /// few seconds on a lone ESP32 DevKitC in each mode; what it printed is matched with what it should print there (a
    /// sensor library on a board with no sensor reports none). --esp32-libs writes the table (see the Code guide's
    /// "ESP32 uyumluluğu"). The libraries come from a folder (--esp32-libroot), installed there by arduino-cli.
    /// </summary>
    internal static class Esp32LibraryMatrix
    {
        /// <param name="Peer">A second DevKitC beside the board, in the fast mode, running this sketch (a client for a server, say); its line counts too.</param>
        private sealed record Case(string Library, string Folder, string Sketch, string Expect, string Note = "", int[]? Pins = null, string? Peer = null,
            double Seconds = 0);

        // a fast-mode client for the web server row
        private const string WebServerPeer = @"#include <WiFi.h>
#include <HTTPClient.h>
String get(const char* path,const char* password=nullptr){HTTPClient h;h.begin(String(""http://192.168.4.1"")+path);if(password)h.setAuthorization(""pilot"",password);int c=h.GET();String r=String(c);if(c==200)r+="":""+h.getString();h.end();return r;}
void setup(){Serial.begin(115200);delay(1500);WiFi.begin(""kart"",""12345678"");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<20000)delay(50);
String r=get(""/led/5/ac"")+"" ""+get(""/sayi/42"")+"" ""+get(""/sayi/x"")+"" ""+get(""/gizli"")+"" ""+get(""/gizli"",""yanlis"")+"" ""+get(""/gizli"",""esp32"")+"" ""+get(""/parca"");
Serial.printf(""SONUC %s\n"",r.c_str());}
void loop(){delay(100);}
";

        // [ble] a fast-mode Bluedroid-API client for the BLE server rows: finds the service, reads, subscribes, writes
        private const string BleClientPeer = @"#include <BLEDevice.h>
static BLEUUID svc(""4fafc201-1fb5-459e-8fcc-c5c9c331914b"");
static BLEUUID chr(""beb5483e-36e1-4688-b7f5-ea07361b26a8"");
volatile int notes = 0;
static void onNotify(BLERemoteCharacteristic *c, uint8_t *d, size_t n, bool isNotify) { notes++; }
void setup() {
  Serial.begin(115200);
  BLEDevice::init(""rw-istemci"");
  delay(1000);
  BLEScan *sc = BLEDevice::getScan();
  sc->setActiveScan(true);
  BLEScanResults *r = sc->start(2, false);
  BLEAdvertisedDevice *found = nullptr;
  for (int i = 0; i < r->getCount(); i++) {
    BLEAdvertisedDevice d = r->getDevice(i);
    if (d.haveServiceUUID() && d.isAdvertisingService(svc)) found = new BLEAdvertisedDevice(d);
  }
  if (!found) { Serial.println(""SONUC bulunamadi""); return; }
  BLEClient *c = BLEDevice::createClient();
  bool ok = c->connect(found);
  BLERemoteService *s = ok ? c->getService(svc) : nullptr;
  BLERemoteCharacteristic *ch = s ? s->getCharacteristic(chr) : nullptr;
  String v = ch ? ch->readValue() : String(""yok"");
  if (ch) { ch->registerForNotify(onNotify); ch->writeValue(""selam""); }
  delay(2000);
  Serial.printf(""SONUC baglandi=%d okunan=%s bildirim=%d\n"", ok ? 1 : 0, v.c_str(), notes > 5 ? 5 : notes);
}
void loop() { delay(100); }
";

        // Each sketch prints one line starting "SONUC " once it has used the library; Expect is a regex over that line, with
        // each of Pins' final output added to it (" p18=1000 Hz %25.0", or the level) so the two modes' waves compare too.
        private static readonly Case[] Cases =
        {
            // not a library: a sketch written for the 2.x core (LEDC by channel, the 2.x timers, the IDF 4.4 task watchdog)
            new Case("Arduino-ESP32 2.x çağrıları", "",
                "#include <esp_task_wdt.h>\nvolatile int ticks=0;void IRAM_ATTR onTick(){ticks++;}\nvoid setup(){Serial.begin(115200);ledcSetup(3,5000,10);ledcAttachPin(18,3);ledcWrite(3,512);hw_timer_t*t=timerBegin(0,80,true);timerAttachInterrupt(t,&onTick,true);timerAlarmWrite(t,10000,true);timerAlarmEnable(t);int w=esp_task_wdt_init(5,false);delay(105);timerAlarmDisable(t);int n=ticks;delay(50);Serial.printf(\"SONUC duty=%u freq=%u ticks=%d after=%d wdt=%d\\n\",(unsigned)ledcRead(3),(unsigned)ledcReadFreq(3),n,ticks-n,w);}\nvoid loop(){delay(100);}\n",
                @"^SONUC duty=512 freq=5000 ticks=1[01] after=0 wdt=0$", "çekirdek 2.x için yazılmış çizim; gerçek kart derlemesinde rw_esp32_v2.h ile"),
            // not a library of the installed ones: ESP-IDF's software timers and the core's own Ticker, beside a loop that never waits
            new Case("esp_timer ve Ticker", "", @"
#include <esp_timer.h>
#include <Ticker.h>
volatile int ticks = 0, singles = 0, inside = -1, added = 0, onces = 0, turns = 0, calls[2];
esp_timer_handle_t every, single, slow[2];
Ticker a, b, c;
void tick(void*) { ticks++; }
void once(void* arg) { singles += (int)(intptr_t)arg; inside = esp_timer_is_active(single); }
void spin(uint32_t us) { uint32_t t0 = micros(); while (micros() - t0 < us) {} }
void slowly(void* arg) { int i = (int)(intptr_t)arg; if (calls[i]++ == 0) spin(4500); }
void add(int n) { added += n; }
void turn() { turns++; if (turns == 4) c.detach(); }
void onceDone() { onces++; }
esp_timer_handle_t made(esp_timer_cb_t fn, void* arg, bool skip) {
  esp_timer_create_args_t args = {};
  args.callback = fn; args.arg = arg; args.name = ""t""; args.skip_unhandled_events = skip;
  esp_timer_handle_t h = NULL;
  esp_timer_create(&args, &h);
  return h;
}
void setup() {
  Serial.begin(115200);
  delay(200);
  String r = ""SONUC"";
  r += "" yok="" + String((int)esp_timer_create(NULL, &every));
  every = made(tick, NULL, false);
  single = made(once, (void*)7, false);
  int r1 = esp_timer_start_periodic(every, 1000), r2 = esp_timer_start_periodic(every, 1000);
  uint64_t expiry = 0;
  int r3 = esp_timer_delete(every), r4 = esp_timer_get_expiry_time(every, &expiry);
  r += "" kod="" + String(r1) + "","" + String(r2) + "","" + String(r3) + "","" + String(r4);
  esp_timer_start_once(single, 2500);
  spin(5000);
  int r5 = esp_timer_stop(single), r6 = esp_timer_restart(single, 100);
  r += "" tek="" + String(singles) + "","" + String(inside) + "","" + String(r5) + "","" + String(r6);
  esp_timer_start_once(single, 50000);
  int r7 = esp_timer_restart(single, 1000);
  spin(1700);
  r += "" yeniden="" + String(r7) + "","" + String(singles);
  for (int i = 0; i < 2; i++) {
    slow[i] = made(slowly, (void*)(intptr_t)i, i == 1);
    esp_timer_start_periodic(slow[i], 1000);
    spin(10300);
    esp_timer_stop(slow[i]);
  }
  r += "" geciken="" + String(calls[0]) + "","" + String(calls[1]);
  int t0 = ticks;
  a.attach_ms(10, add, 5);
  b.once(0.02f, onceDone);
  c.attach_ms(3, turn);
  spin(95000);
  int passed = ticks - t0;
  r += "" ticker="" + String(added) + "","" + String(onces) + "","" + String(turns) + "","" + String(a.active()) + String(b.active()) + String(c.active());
  a.detach();
  spin(30000);
  r += "" sonra="" + String(added) + "" tik="" + String(passed >= 94 && passed <= 96 ? 95 : passed);
  Serial.println(r);
}
void loop() { delay(100); }
",
                @"^SONUC yok=258 kod=0,259,259,262 tek=7,1,259,259 yeniden=0,14 geciken=10,6 ticker=45,1,4,100 sonra=45 tik=95$", "1 ms'lik zamanlayıcı beklemeyen bir döngünün yanında; 4,5 ms süren çağrıdan sonra kaçanlar ardı ardına ya da atlanarak"),
            // not a library: FreeRTOS's software timers, event groups, stream and message buffers
            new Case("FreeRTOS zamanlayıcı, olay grubu, akış tamponu", "", @"
#include <freertos/timers.h>
#include <freertos/event_groups.h>
#include <freertos/stream_buffer.h>
#include <freertos/message_buffer.h>
int counted = 0;
volatile int firedAt = -1, pended = 0, deleted = 0, active = -1;
TickType_t t0;
String who;
EventGroupHandle_t group;
StreamBufferHandle_t bytes;
MessageBufferHandle_t messages;
volatile int metAt[4], metWith[4];
void onEvery(TimerHandle_t t) { int* n = (int*)pvTimerGetTimerID(t); if (++*n == 5) xTimerStop(t, 0); }
void onSingle(TimerHandle_t t) { firedAt = xTaskGetTickCount() - t0; who = pcTaskGetName(NULL); active = xTimerIsTimerActive(t); }
void onGone(TimerHandle_t t) { xTimerDelete(t, 0); deleted++; }
void later(void* p, uint32_t n) { pended += (int)(intptr_t)p * 10 + n; }
void meets(void* arg) {
  int me = (int)(intptr_t)arg;
  vTaskDelay(5 * me);
  metWith[me] = xEventGroupSync(group, 1 << me, 0x0E, portMAX_DELAY);
  metAt[me] = xTaskGetTickCount() - t0;
  vTaskDelete(NULL);
}
void sender(void*) {
  for (int i = 0; i < 10; i++) { char c = 'a' + i; xStreamBufferSend(bytes, &c, 1, portMAX_DELAY); vTaskDelay(1); }
  const char* words[] = { ""one"", ""a longer message"", ""x"" };
  for (const char* w : words) xMessageBufferSend(messages, w, strlen(w), portMAX_DELAY);
  vTaskDelay(portMAX_DELAY);
}
void setup() {
  Serial.begin(115200);
  delay(200);
  String r = ""SONUC"";
  TimerHandle_t every = xTimerCreate(""every"", pdMS_TO_TICKS(10), pdTRUE, &counted, onEvery);
  static StaticTimer_t room;
  TimerHandle_t single = xTimerCreateStatic(""single"", pdMS_TO_TICKS(20), pdFALSE, NULL, onSingle, &room);
  xTimerStart(every, 0);
  delay(95);
  r += "" sayi="" + String(counted) + "","" + String((int)xTimerIsTimerActive(every));
  xTimerReset(every, 0);
  delay(25);
  int mid = counted;
  xTimerChangePeriod(every, 5, 0);
  delay(23);
  xTimerStop(every, 0);
  r += "","" + String(mid) + "","" + String(counted - mid);
  t0 = xTaskGetTickCount();
  xTimerStart(single, 0);
  delay(15);
  xTimerReset(single, 0);
  delay(40);
  r += "" tek="" + String(firedAt) + "","" + String(active) + "","" + who;
  xTimerStart(xTimerCreate(""gone"", 2, pdTRUE, NULL, onGone), 0);
  xTimerPendFunctionCall(later, (void*)4, 2, 0);
  delay(20);
  r += "" silinen="" + String(deleted) + "" sonraya="" + String(pended);
  group = xEventGroupCreate();
  t0 = xTaskGetTickCount();
  for (int i = 1; i <= 3; i++) xTaskCreate(meets, ""meets"", 3072, (void*)(intptr_t)i, 1 + i, NULL);
  delay(30);
  r += "" bulusma="";
  for (int i = 1; i <= 3; i++) r += String(metAt[i]) + "":"" + String(metWith[i]) + "" "";
  r += ""kalan="" + String((int)xEventGroupGetBits(group));
  t0 = xTaskGetTickCount();
  int none = xEventGroupWaitBits(group, BIT4 | BIT5, pdTRUE, pdTRUE, 7);
  int waited = xTaskGetTickCount() - t0;
  xEventGroupSetBits(group, BIT4 | BIT0);
  int any = xEventGroupWaitBits(group, BIT4 | BIT5, pdTRUE, pdFALSE, 0);
  r += "" bit="" + String(none) + "","" + String(waited) + "","" + String(any) + "","" + String((int)xEventGroupGetBits(group));
  bytes = xStreamBufferCreate(16, 8);
  messages = xMessageBufferCreate(64);
  xTaskCreate(sender, ""sender"", 3072, NULL, 1, NULL);
  char got[32] = { 0 };
  int n = xStreamBufferReceive(bytes, got, sizeof got, portMAX_DELAY);
  r += "" akis="" + String(n) + ""/"" + String(got);
  delay(10);
  n = xStreamBufferReceive(bytes, got, sizeof got, 0);
  r += ""+"" + String(n) + "" ileti="" + String((int)xMessageBufferSpacesAvailable(messages));
  for (int i = 0; i < 3; i++) {
    n = xMessageBufferReceive(messages, got, i == 1 ? 10 : (int)sizeof got, 0);
    if (n == 0) { r += "",0""; n = xMessageBufferReceive(messages, got, sizeof got, 0); }
    got[n] = 0;
    r += "","" + String(got);
  }
  Serial.println(r);
}
void loop() { delay(100); }
",
                @"^SONUC sayi=5,0,7,4 tek=35,0,Tmr Svc silinen=1 sonraya=42 bulusma=15:14 15:14 15:14 kalan=0 bit=0,7,17,1 akis=8/abcdefgh\+2 ileti=32,one,0,a longer message,x$", "`xTimer`, `xEventGroupSync`, akış ve ileti tamponları; değerler çekirdeğin kendisinin"),
            // not a library: mbedTLS on the chip's SHA and AES accelerators (the byte buffers unaligned, as the chip allows)
            new Case("mbedTLS (SHA, AES)", "", @"// SHA-1/256/384/512 and AES-128 through mbedTLS, on the chip's accelerators (FIPS test vectors)
#include <mbedtls/sha1.h>
#include <mbedtls/sha256.h>
#include <mbedtls/sha512.h>
#include <mbedtls/aes.h>
static String hex(const uint8_t* b, int n) { String s; char t[3]; for (int i = 0; i < n; i++) { snprintf(t, 3, ""%02x"", b[i]); s += t; } return s; }
void setup() {
  Serial.begin(115200);
  const unsigned char abc[3] = {'a', 'b', 'c'};
  static unsigned char aa[200]; memset(aa, 'a', sizeof aa);
  uint8_t o[64];
  String r = ""SONUC"";
  mbedtls_sha1(abc, 3, o); r += "" s1="" + hex(o, 4);
  mbedtls_sha256(aa, sizeof aa, o, 0); r += "" s256="" + hex(o, 4);
  mbedtls_sha512(abc, 3, o, 1); r += "" s384="" + hex(o, 4);
  mbedtls_sha512(aa, sizeof aa, o, 0); r += "" s512="" + hex(o, 4);
  uint8_t key[16], pt[16], ct[16], back[16];
  for (int i = 0; i < 16; i++) { key[i] = i; pt[i] = i * 0x11; }
  mbedtls_aes_context a; mbedtls_aes_init(&a);
  mbedtls_aes_setkey_enc(&a, key, 128); mbedtls_aes_crypt_ecb(&a, MBEDTLS_AES_ENCRYPT, pt, ct);
  mbedtls_aes_setkey_dec(&a, key, 128); mbedtls_aes_crypt_ecb(&a, MBEDTLS_AES_DECRYPT, ct, back);
  r += "" aes="" + hex(ct, 4) + "" geri="" + hex(back + 12, 4);
  Serial.println(r);
}
void loop() { delay(100); }
",
                @"^SONUC s1=a9993e36 s256=c2a908d9 s384=cb00753f s512=4b11459c aes=69c4e0d8 geri=ccddeeff$", "FIPS test vektörleri; hızlı modda mbedTLS yok"),
            // not a library: mbedTLS's big numbers on the chip's RSA accelerator (every product and every exp_mod runs on it)
            new Case("mbedTLS (RSA, büyük sayılar)", "", @"// exp_mod with 300-, 1024- and 2048-bit moduli, a 1024 × 1024-bit product and a modular inverse; each result mod 65521 (mod_int takes a divisor under 2^16 with 32-bit limbs)
#include <mbedtls/bignum.h>
static mbedtls_mpi_sint rem(const mbedtls_mpi* v) { mbedtls_mpi_uint r; mbedtls_mpi_mod_int(&r, v, 65521); return (mbedtls_mpi_sint)r; }
static void pow2(mbedtls_mpi* v, int bits, int add) { mbedtls_mpi_lset(v, 1); mbedtls_mpi_shift_l(v, bits); if (add >= 0) mbedtls_mpi_add_int(v, v, add); else mbedtls_mpi_sub_int(v, v, -add); }
void setup() {
  Serial.begin(115200);
  mbedtls_mpi m, x, y, z; mbedtls_mpi_init(&m); mbedtls_mpi_init(&x); mbedtls_mpi_init(&y); mbedtls_mpi_init(&z);
  String r = ""SONUC"";
  pow2(&m, 2048, -159); mbedtls_mpi_read_string(&x, 16, ""123456789ABCDEF0FEDCBA9876543210""); mbedtls_mpi_lset(&y, 65537);
  int e = mbedtls_mpi_exp_mod(&z, &x, &y, &m, NULL); r += "" e2048="" + String((long)rem(&z));
  pow2(&m, 1023, 643); mbedtls_mpi_lset(&x, 3); pow2(&y, 1000, -1);
  e |= mbedtls_mpi_exp_mod(&z, &x, &y, &m, NULL); r += "" e1024="" + String((long)rem(&z));
  mbedtls_mpi_lset(&x, 65537); e |= mbedtls_mpi_inv_mod(&z, &x, &m); r += "" inv="" + String((long)rem(&z));
  pow2(&m, 300, 157); mbedtls_mpi_lset(&x, 7); pow2(&y, 299, 5);
  e |= mbedtls_mpi_exp_mod(&z, &x, &y, &m, NULL); r += "" e300="" + String((long)rem(&z));
  pow2(&x, 1023, -1); pow2(&y, 1020, 12345);
  e |= mbedtls_mpi_mul_mpi(&z, &x, &y); r += "" mul="" + String((long)rem(&z)) + "" bit="" + String((int)mbedtls_mpi_bitlen(&z));
  Serial.println(r + "" hata="" + String(e));
}
void loop() { delay(100); }
",
                @"^SONUC e2048=26347 e1024=35466 inv=45654 e300=1965 mul=17761 bit=2044 hata=0$", "Python'un pow() ile hesaplanan değerler; hızlı modda mbedTLS yok"),
            new Case("ArduinoJson", "ArduinoJson",
                "#include <ArduinoJson.h>\nvoid setup(){Serial.begin(115200);JsonDocument d;deserializeJson(d,\"{\\\"a\\\":1,\\\"b\\\":[2,3]}\");d[\"c\"]=4.5;String s;serializeJson(d,s);Serial.printf(\"SONUC a=%d b1=%d %s\\n\",(int)d[\"a\"],(int)d[\"b\"][1],s.c_str());}\nvoid loop(){delay(100);}\n",
                @"^SONUC a=1 b1=3 \{""a"":1,""b"":\[2,3\],""c"":4\.5\}$"),
            new Case("PubSubClient", "PubSubClient",
                "#include <WiFi.h>\n#include <PubSubClient.h>\nWiFiClient net;PubSubClient mqtt(net);String got;\nvoid cb(char* topic,byte* p,unsigned int n){got=String(topic)+\"=\";for(unsigned int i=0;i<n;i++)got+=(char)p[i];}\nvoid setup(){Serial.begin(115200);WiFi.begin(\"RobotWin\",\"12345678\");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<4000)delay(50);mqtt.setServer(\"broker.robotwin\",1883);mqtt.setCallback(cb);bool ok=mqtt.connect(\"rw-esp32\");if(ok){mqtt.subscribe(\"rw/test\");mqtt.publish(\"rw/test\",\"merhaba\");unsigned long t1=millis();while(got.length()==0&&millis()-t1<3000){mqtt.loop();delay(10);}}Serial.printf(\"SONUC wifi=%d connect=%d state=%d got=%s\\n\",WiFi.status()==WL_CONNECTED,ok,mqtt.state(),got.c_str());}\nvoid loop(){delay(100);}\n",
                @"^SONUC wifi=1 connect=1 state=0 got=rw/test=merhaba$", "dünyanın internet sunucusundaki MQTT aracısı: ad DNS ile çözülür, ileti aracıdan geri gelir"),
            // [netsrv-tls] MQTT over TLS: the board's TLS (mbedTLS on the chip) to the world server's 8883
            new Case("PubSubClient (TLS, 8883)", "PubSubClient",
                "#include <WiFi.h>\n#include <WiFiClientSecure.h>\n#include <PubSubClient.h>\nWiFiClientSecure net;PubSubClient mqtt(net);String got;\nvoid cb(char* topic,byte* p,unsigned int n){got=String(topic)+\"=\";for(unsigned int i=0;i<n;i++)got+=(char)p[i];}\nvoid setup(){Serial.begin(115200);WiFi.begin(\"RobotWin\",\"12345678\");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<4000)delay(50);net.setInsecure();mqtt.setServer(\"broker.robotwin\",8883);mqtt.setCallback(cb);bool ok=mqtt.connect(\"rw-tls\");if(ok){mqtt.subscribe(\"rw/tls\");mqtt.publish(\"rw/tls\",\"gizli\");unsigned long t1=millis();while(got.length()==0&&millis()-t1<4000){mqtt.loop();delay(10);}}Serial.printf(\"SONUC tls=%d connect=%d got=%s\\n\",net.connected()?1:0,ok,got.c_str());}\nvoid loop(){delay(100);}\n",
                @"^SONUC tls=1 connect=1 got=rw/tls=gizli$", "WiFiClientSecure + setInsecure(): gerçek yongada mbedTLS el sıkışması; hızlı modda şifreleme atlanır"),
            new Case("HTTPS (HTTPClient + WiFiClientSecure)", "",
                "#include <WiFi.h>\n#include <WiFiClientSecure.h>\n#include <HTTPClient.h>\nvoid setup(){Serial.begin(115200);WiFi.begin(\"RobotWin\",\"12345678\");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<4000)delay(50);WiFiClientSecure c;c.setInsecure();HTTPClient h;h.begin(c,\"https://sunucu.robotwin/time\");int code=h.GET();String body=h.getString();h.end();Serial.printf(\"SONUC https=%d unix=%d\\n\",code,body.indexOf(\"unixtime\")>0);}\nvoid loop(){delay(100);}\n",
                @"^SONUC https=200 unix=1$", "443'te TLS; gerçek yongada mbedTLS"),
            // [ble] Bluedroid's scanner: in the hardware-compatible mode over the emulator's HCI controller, the beacon beside the board
            new Case("BLE (BLEDevice, tarama)", "",
                "#include <BLEDevice.h>\n#include <BLEScan.h>\nvoid setup(){Serial.begin(115200);BLEDevice::init(\"rw-tarayici\");BLEScan* s=BLEDevice::getScan();s->setActiveScan(true);BLEScanResults* r=s->start(2,false);int found=0;for(int i=0;i<r->getCount();i++){if(r->getDevice(i).getName()==\"RW-Beacon\")found=1;}Serial.printf(\"SONUC isaretci=%d\\n\",found);}\nvoid loop(){delay(100);}\n",
                @"^SONUC isaretci=1$", "Bluedroid'in tarayıcısı; donanım uyumlu modda emülatörün HCI denetleyicisi üzerinden"),
            // not a library: the core's HTTPClient against the world's server (GET, POST, reading back what was posted)
            new Case("HTTPClient (çekirdek)", "",
                "#include <WiFi.h>\n#include <HTTPClient.h>\nvoid setup(){Serial.begin(115200);WiFi.begin(\"RobotWin\",\"12345678\");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<4000)delay(50);HTTPClient h;h.begin(\"http://sunucu.robotwin/time\");int code=h.GET();String body=h.getString();h.end();HTTPClient p;p.begin(\"http://sunucu.robotwin/veri\");p.addHeader(\"Content-Type\",\"text/plain\");int pc=p.POST(\"sicak=1\");p.end();HTTPClient g;g.begin(\"http://sunucu.robotwin/veri\");int gc=g.GET();String back=g.getString();g.end();Serial.printf(\"SONUC get=%d unix=%d post=%d read=%d back=%s\\n\",code,body.indexOf(\"unixtime\")>0,pc,gc,back.c_str());}\nvoid loop(){delay(100);}\n",
                @"^SONUC get=200 unix=1 post=200 read=200 back=sicak=1$", "dünyanın internet sunucusu: /time ve gönderilenin geri okunması"),
            // not a library: SNTP through the gateway's DNS to the world's server
            new Case("NTP saati (çekirdek)", "",
                "#include <WiFi.h>\n#include <time.h>\nvoid setup(){Serial.begin(115200);WiFi.begin(\"RobotWin\",\"12345678\");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<4000)delay(50);configTime(0,0,\"pool.ntp.org\");struct tm tm;bool ok=getLocalTime(&tm,10000);Serial.printf(\"SONUC ntp=%d year=%d\\n\",ok,ok?tm.tm_year+1900:0);}\nvoid loop(){delay(100);}\n",
                @"^SONUC ntp=1 year=20[2-9][0-9]$", "configTime + getLocalTime: pool.ntp.org dünyanın sunucusuna çözülür", Seconds: 16),
            // [uyku-uyandirma] [dokunma-kesmesi] [led-solma] [ornek-uyum] not libraries: the core's calls that wait on the chip's own parts
            new Case("Uykudan uyanma (EXT0, EXT1, dokunma)", "", @"#include ""driver/rtc_io.h""
RTC_DATA_ATTR int starts=0;RTC_DATA_ATTR char said[120];
void none(){}
void setup(){Serial.begin(115200);if(starts++==0)said[0]=0;
uint64_t e=esp_sleep_get_ext1_wakeup_status();char one[48];
snprintf(one,sizeof one,""%s%d:%lx%08lx:%d"",starts>1?"" "":"""",(int)esp_sleep_get_wakeup_cause(),(unsigned long)(e>>32),(unsigned long)e,(int)esp_sleep_get_touchpad_wakeup_status());strcat(said,one);
switch(starts){
case 1:rtc_gpio_pullup_en(GPIO_NUM_33);rtc_gpio_pulldown_dis(GPIO_NUM_33);esp_sleep_enable_ext0_wakeup(GPIO_NUM_33,0);esp_sleep_enable_timer_wakeup(100000);break;
case 2:rtc_gpio_pullup_en(GPIO_NUM_33);rtc_gpio_pulldown_dis(GPIO_NUM_33);rtc_gpio_pullup_dis(GPIO_NUM_32);rtc_gpio_pulldown_en(GPIO_NUM_32);esp_sleep_enable_ext1_wakeup((1ULL<<33)|(1ULL<<32),ESP_EXT1_WAKEUP_ANY_HIGH);break;
case 3:rtc_gpio_pullup_dis(GPIO_NUM_25);rtc_gpio_pulldown_en(GPIO_NUM_25);rtc_gpio_pullup_dis(GPIO_NUM_32);rtc_gpio_pulldown_en(GPIO_NUM_32);esp_sleep_enable_ext1_wakeup((1ULL<<25)|(1ULL<<32),ESP_EXT1_WAKEUP_ALL_LOW);break;
case 4:touchAttachInterrupt(32,none,200);touchSleepWakeUpEnable(32,200);break;
default:Serial.printf(""SONUC %s hata=%d\n"",said,(int)esp_sleep_enable_ext1_wakeup(1ULL<<5,ESP_EXT1_WAKEUP_ANY_HIGH));return;}
Serial.flush();esp_deep_sleep_start();}
void loop(){delay(100);}
",
                @"^SONUC 0:000000000:-1 4:000000000:-1 3:200000000:-1 3:102000000:-1 5:000000000:512 hata=258$", "uyku bacağının çekme direnci uykuda da tutar; hangi bacağın uyandırdığı okunur", Seconds: 6),
            new Case("Dokunma kesmesi", "", @"volatile int calls=0;volatile int last=-1;
void touched(void* arg){calls=calls+1;*(volatile int*)arg=touchInterruptGetLastStatus(4);}
void setup(){Serial.begin(115200);unsigned long t0=micros();int a=touchRead(32),b=touchRead(33);int first=(micros()-t0+2500)/5000;
touchAttachInterruptArg(4,touched,(void*)&last,40);delay(100);int n1=calls,l1=last;
touchAttachInterruptArg(4,touched,(void*)&last,a+50);delay(100);int n2=calls,l2=last;
touchDetachInterrupt(4);touchAttachInterrupt(4,nullptr,40);delay(100);
Serial.printf(""SONUC okuma=%d,%d sure=%d birakma=%d,%d dokunma=%d,%d sonra=%d durum=%d\n"",a,b,first,n1,l1,n2,l2,calls,touchInterruptGetLastStatus(4));}
void loop(){delay(100);}
",
                @"^SONUC okuma=75,75 sure=(9|10) birakma=1,0 dokunma=2,1 sonra=2 durum=0$", "süzülmüş değer eşiğin altına inince ve geri çıkınca kesme gelir; ilk kullanım ölçümü bekler"),
            new Case("LEDC solma (çekirdek ve IDF sürücüsü)", "", @"#include ""driver/ledc.h""
volatile unsigned long ended=0;void done(){ended=micros();}
void setup(){Serial.begin(115200);
ledcAttach(13,5000,8);unsigned long t0=micros();bool ok=ledcFadeWithInterrupt(13,0,255,500,done);delay(230);int mid=ledcRead(13);while(!ended&&micros()-t0<2000000)delay(1);int took=(ended-t0+500)/1000,end=ledcRead(13);
ledc_timer_config_t t={};t.speed_mode=LEDC_LOW_SPEED_MODE;t.duty_resolution=LEDC_TIMER_13_BIT;t.timer_num=LEDC_TIMER_1;t.freq_hz=4000;t.clk_cfg=LEDC_AUTO_CLK;esp_err_t a=ledc_timer_config(&t);
ledc_channel_config_t c={};c.gpio_num=25;c.speed_mode=LEDC_LOW_SPEED_MODE;c.channel=LEDC_CHANNEL_2;c.timer_sel=LEDC_TIMER_1;c.duty=0;esp_err_t b=ledc_channel_config(&c);
ledc_set_duty(LEDC_LOW_SPEED_MODE,LEDC_CHANNEL_2,2048);ledc_update_duty(LEDC_LOW_SPEED_MODE,LEDC_CHANNEL_2);delay(2);int set=ledc_get_duty(LEDC_LOW_SPEED_MODE,LEDC_CHANNEL_2);
ledc_fade_func_install(0);t0=micros();ledc_set_fade_with_time(LEDC_LOW_SPEED_MODE,LEDC_CHANNEL_2,6144,256);ledc_fade_start(LEDC_LOW_SPEED_MODE,LEDC_CHANNEL_2,LEDC_FADE_WAIT_DONE);int idf=(micros()-t0+500)/1000;
Serial.printf(""SONUC cekirdek=%d,%d,%d,%d idf=%d,%d,%d,%d,%d\n"",ok,mid>105&&mid<140,end,took,a,b,set,idf,(int)ledc_get_duty(LEDC_LOW_SPEED_MODE,LEDC_CHANNEL_2));}
void loop(){delay(100);}
",
                @"^SONUC cekirdek=1,1,256,(45\d|46\d|47\d|48\d|49\d|50\d) idf=0,0,2048,25[5-9],6144$", "solma süresini donanım belirler; 500 ms istenen solma tam adımlarla 461 ms sürer"),
            new Case("Özet, HMAC, PBKDF2, base64", "", @"#include <MD5Builder.h>
#include <SHA1Builder.h>
#include <SHA2Builder.h>
#include <HMACBuilder.h>
#include <PBKDF2_HMACBuilder.h>
#include <base64.h>
void setup(){Serial.begin(115200);
MD5Builder m;m.begin();m.add(""abc"");m.calculate();SHA1Builder s1;s1.begin();s1.add(""abc"");s1.calculate();
SHA256Builder s;HMACBuilder h(&s);h.setKey(""key"");h.begin();h.add(""The quick brown fox jumps over the lazy dog"");h.calculate();
PBKDF2_HMACBuilder p(&s,""parola"",""tuz"",100);p.calculate();
SHA512Builder big;String longKey;for(int i=0;i<100;i++)longKey+='k';HMACBuilder h5(&big);h5.setKey(longKey);h5.begin();h5.add(""Robot"");h5.calculate();String t=h5.toString();
Serial.printf(""SONUC %s %s %s %s %s %s\n"",m.toString().substring(0,8).c_str(),s1.toString().substring(0,8).c_str(),h.toString().substring(0,16).c_str(),p.toString().c_str(),t.substring(112).c_str(),base64::encode(""Robots"").c_str());}
void loop(){delay(100);}
",
                @"^SONUC 90015098 a9993e36 f7bc83f430538424 e24963dc3183a977a16bbc9834e17998280a80fbc688eeb2830d0d3439715577 1b970d79a194a69d Um9ib3Rz$", "RFC 1321, 2104, 8018 ve FIPS 180 değerleri"),
            new Case("WiFiMulti ve eşzamansız tarama", "", @"#include <WiFi.h>
#include <WiFiMulti.h>
WiFiMulti multi;
void setup(){Serial.begin(115200);WiFi.mode(WIFI_STA);int first=WiFi.scanNetworks(true);unsigned long t0=millis();while(WiFi.scanComplete()==WIFI_SCAN_RUNNING&&millis()-t0<15000)delay(20);int found=WiFi.scanComplete();WiFi.scanDelete();int gone=WiFi.scanComplete();
multi.addAP(""yok"",""12345678"");multi.addAP(""RoboTwin-Lab"",""12345678"");int st=0;for(int i=0;i<5&&st!=WL_CONNECTED;i++)st=multi.run(15000);
Serial.printf(""SONUC basla=%d bulunan=%d silinen=%d durum=%d ag=%s sta=%d\n"",first,found>0,gone,st,WiFi.SSID().c_str(),WiFi.STA.hasIP());}
void loop(){delay(100);}
",
                @"^SONUC basla=-1 bulunan=1 silinen=-2 durum=3 ag=RoboTwin-Lab sta=1$", "bilinen ağlardan havada olanına bağlanır", Seconds: 40),
            new Case("WebServer (yol kalıbı, parola, parçalı yanıt)", "", @"#include <WiFi.h>
#include <WebServer.h>
#include <uri/UriBraces.h>
#include <uri/UriRegex.h>
WebServer s(80);
void setup(){Serial.begin(115200);WiFi.softAP(""kart"",""12345678"");
s.on(UriBraces(""/led/{}/{}""),[](){s.send(200,""text/plain"",s.pathArg(0)+""=""+s.pathArg(1));});
s.on(UriRegex(""^\\/sayi\\/([0-9]+)$""),HTTP_GET,[](){s.send(200,""text/plain"",s.pathArg(0));});
s.on(""/gizli"",[](){if(!s.authenticateBasicSHA1(""pilot"",""8cb124f8c277c16ec0b2ee00569fd151a08e342b""))return s.requestAuthentication();s.send(200,""text/plain"",""girdi"");});
s.on(""/parca"",[](){s.chunkResponseBegin(""text/plain"");for(int i=0;i<3;i++)s.chunkWrite(""abc"",3);s.chunkResponseEnd();});
s.begin();}
void loop(){s.handleClient();delay(2);}
",
                @"^SONUC 200:5=ac 200:42 404 401 401 200:girdi 200:abcabcabc$", "ikinci bir kart, sunucunun ağına bağlanıp ister", Peer: WebServerPeer, Seconds: 30),
            // [uyku-bellegi] not libraries: the RTC memory and the C library's clock, which go on through deep sleep and a restart
            new Case("RTC belleği (derin uyku)", "",
                "#include <sys/time.h>\nRTC_DATA_ATTR int boots=40;RTC_NOINIT_ATTR uint32_t resets;RTC_NOINIT_ATTR int woke;\nvoid setup(){Serial.begin(115200);if(esp_reset_reason()==ESP_RST_POWERON){resets=0;timeval tv={1750000000,0};settimeofday(&tv,NULL);}boots++;resets++;if(resets<3)esp_deep_sleep(200000);if(resets==3){woke=boots;ESP.restart();}int s=(int)(time(NULL)-1750000000);Serial.printf(\"SONUC uyku=%d acilis=%d sifirlama=%u saat=%d\\n\",woke,boots,(unsigned)resets,s>=1&&s<4);}\nvoid loop(){delay(100);}\n",
                @"^SONUC uyku=43 acilis=41 sifirlama=4 saat=1$", "RTC_DATA_ATTR uykudan, RTC_NOINIT_ATTR yeniden başlatmadan da sağ çıkar", Seconds: 4),
            new Case("C saati ve takvimi", "",
                "#include <time.h>\nvoid setup(){Serial.begin(115200);setenv(\"TZ\",\"CET-1CEST,M3.5.0,M10.5.0/3\",1);tzset();char a[40],b[40];struct tm l;time_t t=1711846799;localtime_r(&t,&l);strftime(a,sizeof a,\"%F %T %Z %V\",&l);t++;localtime_r(&t,&l);strftime(b,sizeof b,\"%c %z\",&l);int back=(int)(mktime(&l)-t);srand(5);int r=rand();Serial.printf(\"SONUC %s|%s|%d|%d|%d\\n\",a,b,back,r,(int)time(NULL)<5);}\nvoid loop(){delay(100);}\n",
                @"^SONUC 2024-03-31 01:59:59 CET 13\|Sun Mar 31 03:00:00 2024 \+0200\|0\|(\d+)\|1$", "yaz saati kuralı, strftime, mktime ve rand yonganın C kütüphanesindeki gibi"),
            new Case("SNTP (esp_sntp)", "",
                "#include <WiFi.h>\n#include <esp_sntp.h>\nvolatile int told=0;void synced(struct timeval* tv){told++;}\nvoid setup(){Serial.begin(115200);sntp_set_time_sync_notification_cb(synced);configTime(3*3600,0,\"pool.ntp.org\");WiFi.begin(\"RobotWin\",\"12345678\");while(WiFi.status()!=WL_CONNECTED)delay(50);unsigned long t0=millis();while(time(nullptr)<1600000000&&millis()-t0<25000)delay(100);time_t now=time(nullptr);struct tm l,g;localtime_r(&now,&l);gmtime_r(&now,&g);Serial.printf(\"SONUC saat=%d bildirim=%d fark=%d\\n\",now>1600000000,told,(l.tm_hour-g.tm_hour+24)%24);}\nvoid loop(){delay(100);}\n",
                @"^SONUC saat=1 bildirim=1 fark=3$", "ağdan önce başlatılan istemci saati arkada ayarlar", Seconds: 30),
            new Case("Adafruit SSD1306", "Adafruit_SSD1306",
                "#include <Wire.h>\n#include <Adafruit_GFX.h>\n#include <Adafruit_SSD1306.h>\nAdafruit_SSD1306 oled(128,64,&Wire,-1);\nvoid setup(){Serial.begin(115200);bool ok=oled.begin(SSD1306_SWITCHCAPVCC,0x3C);oled.clearDisplay();oled.setTextSize(1);oled.setTextColor(SSD1306_WHITE);oled.setCursor(0,0);oled.print(\"RobotWin\");oled.display();Serial.printf(\"SONUC begin=%d w=%d\\n\",ok,oled.width());}\nvoid loop(){delay(100);}\n",
                @"^SONUC begin=[01] w=128$", "ekran takılı değil: çizim çalışır, I²C yanıtsız"),
            new Case("DHT sensor library", "DHT_sensor_library",
                "#include <DHT.h>\nDHT dht(4,DHT22);\nvoid setup(){Serial.begin(115200);dht.begin();delay(2100);float t=dht.readTemperature();Serial.printf(\"SONUC nan=%d\\n\",isnan(t)?1:0);}\nvoid loop(){delay(100);}\n",
                @"^SONUC nan=1$", "duyarga takılı değil: okuma NaN"),
            new Case("DallasTemperature (OneWire)", "DallasTemperature",
                "#include <OneWire.h>\n#include <DallasTemperature.h>\nOneWire ow(4);DallasTemperature ds(&ow);\nvoid setup(){Serial.begin(115200);ds.begin();Serial.printf(\"SONUC count=%d\\n\",ds.getDeviceCount());}\nvoid loop(){delay(100);}\n",
                @"^SONUC count=0$", "duyarga takılı değil: 0 aygıt"),
            new Case("AccelStepper", "AccelStepper",
                "#include <AccelStepper.h>\nAccelStepper st(AccelStepper::DRIVER,18,19);\nvoid setup(){Serial.begin(115200);st.setMaxSpeed(2000);st.setAcceleration(4000);st.moveTo(400);unsigned long t0=millis();while(st.distanceToGo()!=0)st.run();Serial.printf(\"SONUC pos=%ld ms=%lu\\n\",st.currentPosition(),millis()-t0);}\nvoid loop(){delay(100);}\n",
                @"^SONUC pos=400 ms=(\d+)$"),
            new Case("FastLED", "FastLED",
                "#include <FastLED.h>\nCRGB leds[8];\nvoid setup(){Serial.begin(115200);FastLED.addLeds<WS2812B,5,GRB>(leds,8);fill_rainbow(leds,8,0,32);FastLED.show();Serial.printf(\"SONUC r0=%d g0=%d\\n\",leds[0].r,leds[0].g);}\nvoid loop(){delay(100);}\n",
                @"^SONUC r0=255 g0=1$", "fill_rainbow'un doygunluğu 240: yeşil 1"),
            new Case("TinyGPSPlus", "TinyGPSPlus",
                "#include <TinyGPSPlus.h>\nTinyGPSPlus gps;\nconst char* s=\"$GPRMC,123519,A,4807.038,N,01131.000,E,022.4,084.4,230394,003.1,W*6A\\r\\n$GPGGA,123519,4807.038,N,01131.000,E,1,08,0.9,545.4,M,46.9,M,,*47\\r\\n\";\nvoid setup(){Serial.begin(115200);for(const char*p=s;*p;p++)gps.encode(*p);Serial.printf(\"SONUC lat=%.4f lng=%.4f sats=%u\\n\",gps.location.lat(),gps.location.lng(),(unsigned)gps.satellites.value());}\nvoid loop(){delay(100);}\n",
                @"^SONUC lat=48\.1173 lng=11\.5167 sats=8$"),
            new Case("Bounce2", "Bounce2",
                "#include <Bounce2.h>\nBounce b;\nvoid setup(){Serial.begin(115200);b.attach(4,INPUT_PULLUP);b.interval(5);for(int i=0;i<20;i++){b.update();delay(1);}Serial.printf(\"SONUC read=%d\\n\",b.read());}\nvoid loop(){delay(100);}\n",
                @"^SONUC read=1$", "çekme direnciyle boştaki giriş: 1"),
            new Case("Adafruit MPU6050", "Adafruit_MPU6050",
                "#include <Adafruit_MPU6050.h>\nAdafruit_MPU6050 mpu;\nvoid setup(){Serial.begin(115200);Serial.printf(\"SONUC begin=%d\\n\",mpu.begin());}\nvoid loop(){delay(100);}\n",
                @"^SONUC begin=0$", "duyarga takılı değil: bulunamaz"),
            new Case("Adafruit BME280", "Adafruit_BME280_Library",
                "#include <Adafruit_BME280.h>\nAdafruit_BME280 bme;\nvoid setup(){Serial.begin(115200);Serial.printf(\"SONUC begin=%d\\n\",bme.begin(0x76));}\nvoid loop(){delay(100);}\n",
                @"^SONUC begin=0$", "duyarga takılı değil: bulunamaz"),
            new Case("MFRC522", "MFRC522",
                "#include <SPI.h>\n#include <MFRC522.h>\nMFRC522 rfid(5,22);\nvoid setup(){Serial.begin(115200);SPI.begin();rfid.PCD_Init();byte v=rfid.PCD_ReadRegister(MFRC522::VersionReg);Serial.printf(\"SONUC ver=%02X\\n\",v);}\nvoid loop(){delay(100);}\n",
                @"^SONUC ver=(00|FF)$", "okuyucu takılı değil: sürüm 00 / FF"),
            new Case("LiquidCrystal I2C", "LiquidCrystal_I2C",
                "#include <Wire.h>\n#include <LiquidCrystal_I2C.h>\nLiquidCrystal_I2C lcd(0x27,16,2);\nvoid setup(){Serial.begin(115200);lcd.init();lcd.backlight();lcd.print(\"RobotWin\");Serial.printf(\"SONUC ok=1\\n\");}\nvoid loop(){delay(100);}\n",
                @"^SONUC ok=1$", "kütüphane yalnız AVR'yi bildirir; ekran takılı değil"),
            new Case("NewPing", "NewPing",
                "#include <NewPing.h>\nNewPing sonar(12,13,200);\nvoid setup(){Serial.begin(115200);Serial.printf(\"SONUC cm=%lu\\n\",(unsigned long)sonar.ping_cm());}\nvoid loop(){delay(100);}\n",
                @"^SONUC cm=0$", "duyarga takılı değil: yankı yok"),
            new Case("IRremote", "IRremote",
                "#include <IRremote.hpp>\nvoid setup(){Serial.begin(115200);IrSender.begin(4);IrSender.sendNEC(0x10,0x20,0);Serial.printf(\"SONUC sent=1\\n\");}\nvoid loop(){delay(100);}\n",
                @"^SONUC sent=1$"),
            new Case("PID", "PID",
                "#include <PID_v1.h>\ndouble in=20,out=0,set=25;PID pid(&in,&out,&set,2,0.5,0.1,DIRECT);\nvoid setup(){Serial.begin(115200);pid.SetMode(AUTOMATIC);pid.SetSampleTime(10);delay(20);pid.Compute();Serial.printf(\"SONUC out=%.2f\\n\",out);}\nvoid loop(){delay(100);}\n",
                @"^SONUC out=(\d+\.\d\d)$"),
            new Case("NTPClient", "NTPClient",
                "#include <WiFi.h>\n#include <WiFiUdp.h>\n#include <NTPClient.h>\nWiFiUDP udp;NTPClient ntp(udp,\"10.0.0.1\");\nvoid setup(){Serial.begin(115200);WiFi.begin(\"RobotWin\",\"12345678\");unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<4000)delay(50);ntp.begin();bool ok=ntp.forceUpdate();Serial.printf(\"SONUC wifi=%d update=%d\\n\",WiFi.status()==WL_CONNECTED,ok);}\nvoid loop(){delay(100);}\n",
                @"^SONUC wifi=1 update=1$", "dünyanın internet sunucusundaki NTP (10.0.0.1)"),
            new Case("Keypad", "Keypad",
                "#include <Keypad.h>\nchar keys[2][2]={{'1','2'},{'3','4'}};byte rows[2]={13,12};byte cols[2]={14,27};\nKeypad kp(makeKeymap(keys),rows,cols,2,2);\nvoid setup(){Serial.begin(115200);char k=kp.getKey();Serial.printf(\"SONUC key=%d\\n\",(int)k);}\nvoid loop(){delay(100);}\n",
                @"^SONUC key=0$", "tuş takımı takılı değil: tuş yok"),
            new Case("RTClib", "RTClib",
                "#include <RTClib.h>\nRTC_DS3231 rtc;\nvoid setup(){Serial.begin(115200);bool ok=rtc.begin();DateTime t(2024,2,29,12,30,0);Serial.printf(\"SONUC begin=%d unix=%lu dow=%d\\n\",ok,(unsigned long)t.unixtime(),t.dayOfTheWeek());}\nvoid loop(){delay(100);}\n",
                @"^SONUC begin=0 unix=1709209800 dow=4$", "saat modülü takılı değil: bulunamaz; tarih hesabı çalışır"),
            new Case("HX711", "HX711_Arduino_Library",
                "#include <HX711.h>\nHX711 sc;\nvoid setup(){Serial.begin(115200);sc.begin(16,4);pinMode(16,INPUT_PULLDOWN);delay(1);Serial.printf(\"SONUC ready=%d raw=%ld\\n\",sc.is_ready(),sc.read());}\nvoid loop(){delay(100);}\n",
                @"^SONUC ready=1 raw=0$", "çevirici takılı değil, veri ucu aşağı çekili: 24 bit sıfır okunur"),
            new Case("U8g2", "U8g2",
                "#include <Wire.h>\n#include <U8g2lib.h>\nU8G2_SSD1306_128X64_NONAME_F_HW_I2C u8g2(U8G2_R0);\nvoid setup(){Serial.begin(115200);u8g2.begin();u8g2.clearBuffer();u8g2.setFont(u8g2_font_6x10_tf);u8g2.drawStr(0,10,\"RobotWin\");u8g2.sendBuffer();Serial.printf(\"SONUC w=%d\\n\",(int)u8g2.getDisplayWidth());}\nvoid loop(){delay(100);}\n",
                @"^SONUC w=128$", "ekran takılı değil: çizim çalışır, I²C yanıtsız"),
            // [nvs] not libraries: the flash across ESP.restart(), in both modes (the real chip's NVS and file system on the emulator)
            new Case("Preferences ve EEPROM (yeniden başlatmada)", "",
                "#include <Preferences.h>\n#include <EEPROM.h>\nPreferences p;\nvoid setup(){Serial.begin(115200);p.begin(\"rw\",false);int boots=p.getInt(\"boots\",0)+1;p.putInt(\"boots\",boots);p.putString(\"ad\",\"robot\");EEPROM.begin(32);int e0=EEPROM.read(0);if(boots==1)p.putInt(\"ilk\",e0);EEPROM.write(0,boots);EEPROM.commit();if(boots<3){p.end();delay(20);ESP.restart();}\nSerial.printf(\"SONUC boots=%d e0=%d ilk=%d ad=%s tip=%d yanlis=%d uzun=%d\\n\",boots,e0,p.getInt(\"ilk\",-5),p.getString(\"ad\",\"\").c_str(),(int)p.getType(\"boots\"),(int)p.getFloat(\"boots\",-1),(int)p.putInt(\"anahtar-cok-uzun-1\",1));}\nvoid loop(){delay(100);}\n",
                @"^SONUC boots=3 e0=2 ilk=(0|255) ad=robot tip=4 yanlis=-1 uzun=0$", "üç açılış: sayaç, EEPROM'a işlenen bayt, NVS'nin tür ve 15 karakter kuralları; ilk açılıştaki EEPROM baytı iki modda aynı olmalı"),
            new Case("LittleFS (yeniden başlatmada)", "",
                "#include <LittleFS.h>\nvoid setup(){Serial.begin(115200);bool plain=LittleFS.begin(false);if(!plain)LittleFS.begin(true);int boots=0;File b=LittleFS.open(\"/boots.txt\",\"r\");if(b){char s[8]={0};b.read((uint8_t*)s,7);boots=atoi(s);b.close();}boots++;b=LittleFS.open(\"/boots.txt\",\"w\");b.print(boots);b.close();LittleFS.mkdir(\"/d\");File f=LittleFS.open(\"/d/x.txt\",\"a\");f.print(\"ab\");f.close();if(boots<3){delay(20);ESP.restart();}\nFile r=LittleFS.open(\"/d/x.txt\");unsigned sz=r.size();r.close();File root=LittleFS.open(\"/\");int n=0;for(File e=root.openNextFile();e;e=root.openNextFile())n++;bool nofolder=!LittleFS.open(\"/yok/y.txt\",\"w\");Serial.printf(\"SONUC plain=%d boots=%d x=%u kok=%d klasorsuz=%d\\n\",plain,boots,sz,n,nofolder);}\nvoid loop(){delay(100);}\n",
                @"^SONUC plain=1 boots=3 x=6 kok=2 klasorsuz=1$", "üç açılış: biçimlendirme, klasör kuralı, ekleme, dizin"),
            new Case("Kayıtlı Wi-Fi ağı (yeniden başlatmada)", "",
                "#include <WiFi.h>\n#include <esp_wifi.h>\n#include <Preferences.h>\nPreferences p;\nvoid setup(){Serial.begin(115200);p.begin(\"rw2\",false);int boots=p.getInt(\"b\",0)+1;p.putInt(\"b\",boots);WiFi.mode(WIFI_STA);if(boots==1)WiFi.begin(\"RW-Ev\",\"sifre1234\");if(boots<2){delay(200);ESP.restart();}\nwifi_config_t c;esp_wifi_get_config(WIFI_IF_STA,&c);WiFi.begin();unsigned long t0=millis();while(WiFi.status()!=WL_CONNECTED&&millis()-t0<8000)delay(50);Serial.printf(\"SONUC kayitli=%s baglandi=%d\\n\",(char*)c.sta.ssid,WiFi.status()==WL_CONNECTED);}\nvoid loop(){delay(100);}\n",
                @"^SONUC kayitli=RW-Ev baglandi=1$", "WiFi.begin'in kaydettiği ağ yeniden başlatmadan sonra begin() ile"),
            new Case("WiFiManager", "WiFiManager",
                "#include <WiFiManager.h>\nWiFiManager wm;\nvoid setup(){Serial.begin(115200);wm.setConfigPortalTimeout(1);wm.setDebugOutput(false);Serial.printf(\"SONUC ok=1\\n\");}\nvoid loop(){delay(100);}\n",
                @"^SONUC ok=1$"),
            // [ble] NimBLE's own host on the same controller: in the hardware-compatible mode over the emulator's HCI controller
            new Case("NimBLE-Arduino (tarama)", "NimBLE-Arduino",
                "#include <NimBLEDevice.h>\nvoid setup(){Serial.begin(115200);NimBLEDevice::init(\"rw-nimble\");NimBLEScan* s=NimBLEDevice::getScan();s->setActiveScan(true);NimBLEScanResults r=s->getResults(2000,false);int found=0;for(int i=0;i<r.getCount();i++){if(r.getDevice(i)->getName()==\"RW-Beacon\")found=1;}Serial.printf(\"SONUC isaretci=%d\\n\",found);}\nvoid loop(){delay(100);}\n",
                @"^SONUC isaretci=1$", "NimBLE'ın kendi ana makine yığını; donanım uyumlu modda emülatörün HCI denetleyicisi üzerinden"),
            // [ble] NimBLE's GATT server, which the emulator finds over ATT; a fast-mode client beside it reads, writes and subscribes
            new Case("NimBLE-Arduino (sunucu)", "NimBLE-Arduino", @"#include <NimBLEDevice.h>
#define SVC ""4fafc201-1fb5-459e-8fcc-c5c9c331914b""
#define CHR ""beb5483e-36e1-4688-b7f5-ea07361b26a8""
NimBLECharacteristic *ch;
volatile bool connected = false, written = false;
class ServerCb : public NimBLEServerCallbacks {
  void onConnect(NimBLEServer *s, NimBLEConnInfo &info) override { connected = true; Serial.println(""BAGLANDI""); }
  void onDisconnect(NimBLEServer *s, NimBLEConnInfo &info, int reason) override { connected = false; NimBLEDevice::startAdvertising(); }
};
class WriteCb : public NimBLECharacteristicCallbacks {
  void onWrite(NimBLECharacteristic *c, NimBLEConnInfo &info) override { Serial.printf(""YAZILDI %s\n"", c->getValue().c_str()); written = true; }
};
void setup() {
  Serial.begin(115200);
  NimBLEDevice::init(""rw-sunucu"");
  NimBLEServer *s = NimBLEDevice::createServer();
  s->setCallbacks(new ServerCb());
  NimBLEService *svc = s->createService(SVC);
  ch = svc->createCharacteristic(CHR, NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::NOTIFY);
  ch->setCallbacks(new WriteCb());
  ch->setValue(""merhaba"");
  svc->start();
  NimBLEAdvertising *a = NimBLEDevice::getAdvertising();
  a->addServiceUUID(SVC);
  a->enableScanResponse(true);
  a->start();
}
uint32_t n = 0;
void loop() {
  // counts up once the client wrote: its read before that sees the first value (a read later would see the count)
  if (connected && written) { n++; ch->setValue((uint8_t *)&n, 4); ch->notify(); }
  delay(200);
}
",
                @"^SONUC baglandi=1 okunan=merhaba bildirim=5$", "yanında hızlı modda bir BLEClient: bağlanır, okur, yazar, bildirim alır; emülatör sunucunun tablosunu ATT ile bulur",
                Peer: BleClientPeer, Seconds: 8),
        };

        private sealed class ModeResult
        {
            public bool Built;
            public string BuildNote = string.Empty;
            public string? Line;
            public string? Tail;   // with no result line: the last line it printed (a panic, an error)
            public string Serial = string.Empty;
            public bool Ran;
        }

        /// <param name="filter">Only the libraries whose name holds one of these (comma separated), or null for all.</param>
        public static int Run(string reportPath, string libraryRoot, double seconds, string? filter = null)
        {
            ArduinoCompiler.SessionLibraryRoots.Add(libraryRoot);
            var only = filter?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            // what a mode printed when it did not give the expected line, beside the report
            string serialDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath)) ?? ".", Path.GetFileNameWithoutExtension(reportPath) + "-seri");
            var report = new StringBuilder();
            report.AppendLine($"ESP32 kütüphane uyumluluğu · Arduino-ESP32 {ArduinoCompiler.Esp32CoreVersion} · {DateTime.Now:yyyy-MM-dd HH:mm}");
            report.AppendLine();
            report.AppendLine("| Kütüphane | Sürüm | Hızlı: derleme | Hızlı: çalışma | Donanım: derleme | Donanım: çalışma | Not |");
            report.AppendLine("| --- | --- | --- | --- | --- | --- | --- |");
            int failures = 0;
            foreach (var c in Cases)
            {
                if (only != null && !only.Any(o => c.Library.Contains(o, StringComparison.OrdinalIgnoreCase))) continue;
                string version = c.Folder.Length == 0 ? "—" : VersionOf(Path.Combine(libraryRoot, c.Folder));
                var fast = Fast(c, seconds);
                var hard = ArduinoCompiler.Esp32ToolchainInstalled ? Hardware(c, seconds) : new ModeResult { BuildNote = "araç zinciri yok" };
                if (!fast.Ran || !hard.Ran) failures++;
                foreach (var (r, mode) in new[] { (fast, "hizli"), (hard, "donanim") })
                {
                    if (r.Ran || r.Serial.Length == 0) continue;
                    Directory.CreateDirectory(serialDir);
                    File.WriteAllText(Path.Combine(serialDir, Regex.Replace(c.Library, @"[^A-Za-z0-9]+", "_") + "-" + mode + ".txt"), r.Serial, new UTF8Encoding(false));
                }

                string note = c.Note;
                if (fast.Line != null && hard.Line != null && fast.Line != hard.Line) note = (note.Length > 0 ? note + "; " : string.Empty) + $"hızlı `{fast.Line}`, donanım `{hard.Line}`";
                else if ((fast.Line ?? hard.Line) is { } line) note = (note.Length > 0 ? note + "; " : string.Empty) + $"`{line}`";
                report.AppendLine($"| {c.Library} | {version} | {Mark(fast.Built, fast.BuildNote)} | {Ran(fast)} | {Mark(hard.Built, hard.BuildNote)} | {Ran(hard)} | {note.Replace("|", "\\|")} |");
                File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
            }

            File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
            return failures == 0 ? 0 : 1;
        }

        private static string Mark(bool ok, string note) => ok ? "✓" : "— " + note.Replace("|", "\\|");

        private static string Ran(ModeResult r) => !r.Built ? "" : r.Ran ? "✓"
            : r.Line == null ? "— çıktı yok" + (r.Tail != null ? " (son satır: `" + r.Tail.Replace("|", "\\|").Replace("`", "'") + "`)" : string.Empty)
            : "— beklenmeyen: `" + r.Line + "`";

        private static string VersionOf(string folder)
        {
            string props = Path.Combine(folder, "library.properties");
            if (!File.Exists(props)) return "?";
            var line = File.ReadAllLines(props).FirstOrDefault(l => l.StartsWith("version=", StringComparison.Ordinal));
            return line?.Substring(8).Trim() ?? "?";
        }

        private static ModeResult Fast(Case c, double seconds)
        {
            var r = new ModeResult();
            var build = ArduinoCompiler.CompileEsp32(c.Sketch);
            r.Built = build.Success;
            if (!r.Built)
            {
                r.BuildNote = FirstError(build);
                r.Serial = BuildLog(build);   // the whole log goes to the dump folder with the serial dumps
                return r;
            }

            Run(c, r, Esp32Parts.FastMode, seconds);
            return r;
        }

        private static ModeResult Hardware(Case c, double seconds)
        {
            var r = new ModeResult();
            var build = ArduinoCompiler.EnsureEsp32HardwareBuildAsync(c.Sketch).GetAwaiter().GetResult();
            r.Built = build.Success && ArduinoCompiler.CachedEsp32Hardware(c.Sketch) != null;
            if (!r.Built)
            {
                r.BuildNote = FirstError(build);
                r.Serial = BuildLog(build);
                return r;
            }

            Run(c, r, Esp32Parts.HardwareMode, seconds);
            return r;
        }

        /// <summary>A failed build's diagnostics and log, for the dump folder.</summary>
        private static string BuildLog(BuildResult build) =>
            string.Join("\n", build.Diagnostics.Select(d => d.ToString())) + "\n\n" + build.Log;

        private static string FirstError(BuildResult build)
        {
            var e = build.Diagnostics.FirstOrDefault(d => d.IsError);
            string text = e != null ? e.Message : build.Log.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)) ?? "derlenmedi";
            text = Regex.Replace(text, @"\s+", " ");
            return text.Length > 120 ? text.Substring(0, 120) + "…" : text;
        }

        private static void Run(Case c, ModeResult r, string mode, double seconds)
        {
            seconds = Math.Max(seconds, c.Seconds);
            var w = new WorldDocument();
            var esp = w.AddComponent(PartLibrary.Default, Esp32Parts.DevKitCId, new WorldPose());
            if (c.Peer != null)
            {
                var peer = w.AddComponent(PartLibrary.Default, Esp32Parts.DevKitCId, new WorldPose { X = 1.5 });
                peer.IsStatic = true;
                peer.Parameters[Esp32Parts.ModeKey] = Esp32Parts.FastMode;
                peer.Firmware = new FirmwareSource { Target = ArduinoCompiler.Esp32Target, FileName = "es.ino", Source = c.Peer };
            }

            w.AddComponent(PartLibrary.Default, RobotTwin.CoreSim.Design.WirelessParts.NetServerId, new WorldPose { X = 2 });   // [netsrv] the world's internet
            w.AddComponent(PartLibrary.Default, RobotTwin.CoreSim.Design.WirelessParts.BeaconId, new WorldPose { X = 1, Y = 1 });   // [ble] "RW-Beacon" for the scanners
            esp.IsStatic = true;
            esp.Parameters[Esp32Parts.ModeKey] = mode;
            esp.Firmware = new FirmwareSource { Target = ArduinoCompiler.Esp32Target, FileName = "kutuphane.ino", Source = c.Sketch };
            var options = new RunnerOptions
            {
                Esp32Builder = Automation.StudioApiHost.BuildEsp32,
                Esp32HardwareBuilder = source => ArduinoCompiler.CachedEsp32Hardware(source) is { } built
                    ? (File.ReadAllBytes(built.Elf), built.Merged != null ? File.ReadAllBytes(built.Merged) : null)
                    : null,
                Esp32Mode = c.Peer == null ? mode : null   // with a peer each board keeps its own mode
            };

            try
            {
                using var runner = new WorldRunner(w, options);
                runner.Step(seconds);
                string serial = string.Concat(runner.ReadSerial(null, false).Values);
                // the run's events after its serial output in the dump (a board that never started says why there)
                r.Serial = serial + "\n--- olaylar\n" + string.Join("\n", runner.DrainEvents().Select(e => $"[{e.Time:0.000}] {e.Source}: {e.Message}"));
                var lines = serial.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                r.Line = lines.FirstOrDefault(l => l.StartsWith("SONUC ", StringComparison.Ordinal));
                if (r.Line != null && c.Pins != null && runner.Compiled != null)
                {
                    var pins = runner.Compiled.Circuit.Devices.OfType<DigitalPin>().ToList();
                    foreach (int gpio in c.Pins)
                    {
                        var pin = pins.FirstOrDefault(d => d.Id.EndsWith(".IO" + gpio.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
                        r.Line += pin == null ? $" p{gpio}=?"
                            : pin.PwmActive ? string.Format(CultureInfo.InvariantCulture, " p{0}={1:0} Hz %{2:0.0}", gpio, pin.PwmFrequency, pin.PwmDuty * 100)
                            : $" p{gpio}={(pin.Mode == PinMode.OutputHigh ? 1 : 0)}";
                    }
                }

                r.Ran = r.Line != null && Regex.IsMatch(r.Line, c.Expect);
                if (r.Line == null && lines.Count > 0) r.Tail = lines[^1].Length > 90 ? lines[^1].Substring(0, 90) + "…" : lines[^1];
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is IOException || ex is ArgumentException)
            {
                r.Line = "hata: " + ex.Message;
            }
        }
    }
}
