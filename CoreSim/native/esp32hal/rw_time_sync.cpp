/*
 * [netsrv] [cizim-saati] configTime / configTzTime / getLocalTime and esp_sntp.h for the fast mode: SNTP (RFC 4330) to the
 * named servers over the world's network, as the core's lwIP client does it beside the sketch. The name is resolved through
 * the gateway's DNS, a 48-byte request goes to UDP 123 and the server's transmit time sets the chip's clock (rw_clock.cpp).
 * As IDF has it (CONFIG_LWIP_SNTP_STARTUP_DELAY) the first request waits a random 0-5 s; a server that does not answer in
 * 15 s gives way to the next, and when none did the round is repeated after 15 s, then twice as long each time up to 150 s;
 * once set, the clock is asked for again every 3 hours (the core's CONFIG_LWIP_SNTP_UPDATE_DELAY).
 */
#include "Arduino.h"
#include "WiFi.h"
#include "rw_internal.h"
#include "esp_system.h"
#include "esp_sntp.h"

namespace {
const uint32_t kAnswer = 15000, kLongest = 150000;
char g_server[3][64];
uint8_t g_reached[3];
uint32_t g_interval = 10800000;
sntp_sync_mode_t g_mode = SNTP_SYNC_MODE_IMMED;
sntp_sync_status_t g_status = SNTP_SYNC_STATUS_RESET;
esp_sntp_operatingmode_t g_op = ESP_SNTP_OPMODE_POLL;
sntp_sync_time_cb_t g_told = nullptr;
bool g_on = false;
uint32_t g_run = 0;   // the start the client works for
int g_wake;           // what the client's pauses wait on: a new start ends them
bool g_task = false;

uint32_t be32(const uint8_t* p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }

/* false when the client was stopped or started again meanwhile */
bool rest(uint32_t run, uint32_t ms) {
    uint64_t until = rw::now_ns() + rw::ms_to_ns(ms);
    while (g_on && run == g_run && rw::now_ns() < until) rw::wait_on(&g_wake, until);
    return g_on && run == g_run;
}

bool ask(uint32_t run, int server) {
    IPAddress ip;
    if (WiFi.status() != WL_CONNECTED || !WiFi.hostByName(g_server[server], ip)) return false;
    WiFiUDP udp;
    if (!udp.begin(50123)) return false;
    uint8_t pkt[48] = {0};
    pkt[0] = 0x23;   // no leap warning, version 4, mode 3 (client)
    udp.beginPacket(ip, 123);
    udp.write(pkt, sizeof pkt);
    udp.endPacket();
    bool answered = false;
    for (unsigned long start = millis(); !answered && millis() - start < kAnswer;) {
        if (udp.parsePacket() >= 48) {
            udp.read(pkt, sizeof pkt);
            answered = (pkt[0] & 7) == 4 && pkt[1] != 0;   // a server's reply, not a kiss-of-death
            if (!answered) break;
        } else if (!rest(run, 10)) break;
    }
    udp.stop();
    g_reached[server] = (uint8_t)(g_reached[server] << 1 | (answered ? 1 : 0));
    if (!answered) return false;
    struct timeval tv;
    tv.tv_sec = (time_t)((int64_t)be32(pkt + 40) - 2208988800ll);
    tv.tv_usec = (long)((uint64_t)be32(pkt + 44) * 1000000ull >> 32);
    settimeofday(&tv, nullptr);
    g_status = SNTP_SYNC_STATUS_COMPLETED;
    if (g_told) g_told(&tv);
    return true;
}

void client(void*) {
    for (;;) {
        while (!g_on) rw::wait_on(&g_wake, rw::kForever);
        uint32_t run = g_run;
        if (!rest(run, esp_random() % 5000u)) continue;
        for (uint32_t again = kAnswer; g_on && run == g_run;) {
            bool set = false;
            for (int s = 0; s < 3 && !set && g_on && run == g_run; s++)
                if (g_server[s][0]) set = ask(run, s);
            if (!rest(run, set ? g_interval : again)) break;
            again = set ? kAnswer : again * 2 < kLongest ? again * 2 : kLongest;
        }
    }
}

/* the core's setTimeZone(): POSIX counts west of Greenwich; a summer time of an hour has the default rule's days */
void zone(long west, int daylight) {
    char tz[48], summer[24] = "DST";
    int n = west % 3600 ? sprintf(tz, "UTC%ld:%02u:%02u", west / 3600, (unsigned)labs(west % 3600 / 60), (unsigned)labs(west % 60))
                        : sprintf(tz, "UTC%ld", west / 3600);
    if (daylight != 3600) {
        long w = west - daylight;
        if (w % 3600) sprintf(summer, "DST%ld:%02u:%02u", w / 3600, (unsigned)labs(w % 3600 / 60), (unsigned)labs(w % 60));
        else sprintf(summer, "DST%ld", w / 3600);
    }
    strcpy(tz + n, summer);
    setenv("TZ", tz, 1);
    tzset();
}

void start(const char* a, const char* b, const char* c) {
    if (esp_sntp_enabled()) esp_sntp_stop();
    esp_sntp_setoperatingmode(ESP_SNTP_OPMODE_POLL);
    esp_sntp_setservername(0, a);
    esp_sntp_setservername(1, b);
    esp_sntp_setservername(2, c);
    esp_sntp_init();
}
}  // namespace

extern "C" {
void sntp_set_sync_mode(sntp_sync_mode_t mode) { g_mode = mode; }
sntp_sync_mode_t sntp_get_sync_mode(void) { return g_mode; }
sntp_sync_status_t sntp_get_sync_status(void) {
    rw::charge(rw::cost(500.0));
    sntp_sync_status_t s = g_status;
    if (s == SNTP_SYNC_STATUS_COMPLETED) g_status = SNTP_SYNC_STATUS_RESET;
    return s;
}
void sntp_set_sync_status(sntp_sync_status_t status) { g_status = status; }
void sntp_set_time_sync_notification_cb(sntp_sync_time_cb_t callback) { g_told = callback; }
void sntp_set_sync_interval(uint32_t ms) { g_interval = ms < 15000 ? 15000 : ms; }
uint32_t sntp_get_sync_interval(void) { return g_interval; }
bool sntp_restart(void) {
    if (!g_on) return false;
    esp_sntp_stop();
    esp_sntp_init();
    return true;
}
void esp_sntp_setoperatingmode(esp_sntp_operatingmode_t mode) { g_op = mode; }
esp_sntp_operatingmode_t esp_sntp_getoperatingmode(void) { return g_op; }
void esp_sntp_init(void) {
    if (g_on) return;
    g_on = true;
    g_run++;
    g_status = SNTP_SYNC_STATUS_RESET;
    if (!g_task) {
        g_task = true;
        rw::create_task(client, "sntp", 4096, nullptr, 18);
    } else rw::notify(&g_wake);
}
void esp_sntp_stop(void) {
    g_on = false;
    rw::notify(&g_wake);
}
bool esp_sntp_enabled(void) { return g_on; }
void esp_sntp_setservername(uint8_t idx, const char* server) {
    if (idx >= 3) return;
    memset(g_server[idx], 0, sizeof g_server[idx]);
    if (server) strncpy(g_server[idx], server, sizeof g_server[idx] - 1);
}
const char* esp_sntp_getservername(uint8_t idx) { return idx < 3 && g_server[idx][0] ? g_server[idx] : nullptr; }
uint8_t esp_sntp_getreachability(uint8_t idx) { return idx < 3 ? g_reached[idx] : 0; }
void esp_sntp_servermode_dhcp(bool) {}   // the world's router names no time server
}

void configTime(long gmtOffset_sec, int daylightOffset_sec, const char* server1, const char* server2, const char* server3) {
    start(server1, server2, server3);
    zone(-gmtOffset_sec, daylightOffset_sec);
}

void configTzTime(const char* tz, const char* server1, const char* server2, const char* server3) {
    start(server1, server2, server3);
    setenv("TZ", tz ? tz : "", 1);
    tzset();
}

bool getLocalTime(struct tm* info, uint32_t ms) {
    if (!info) return false;
    uint32_t start = millis();
    while (millis() - start <= ms) {
        time_t now;
        time(&now);
        localtime_r(&now, info);
        if (info->tm_year > 2016 - 1900) return true;
        delay(10);
    }
    return false;
}
