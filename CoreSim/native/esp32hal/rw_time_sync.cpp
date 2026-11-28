/*
 * [netsrv] configTime / configTzTime / getLocalTime for the fast mode: SNTP (RFC 4330) to the named server over the
 * world's network, as the core's lwIP SNTP does: the name resolved through the gateway's DNS, a 48-byte request to UDP
 * 123, the server's transmit time taken as the time then; from there the clock runs on the board's own uptime. Until a
 * reply has come getLocalTime() waits up to its timeout and says false, as on the chip. As IDF does
 * (CONFIG_LWIP_SNTP_STARTUP_DELAY), the first request waits a random 0–5 s after configTime().
 */
#include "Arduino.h"
#include "WiFi.h"
#include <time.h>
#include "rw_internal.h"
#include "esp_system.h"

namespace {
char g_server[3][64];
long g_offset = 0;
bool g_started = false, g_synced = false;
double g_epoch = 0;
uint64_t g_at_ns = 0, g_first_ns = 0;

uint32_t be32(const uint8_t* p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }

bool query(uint32_t timeout_ms) {
    unsigned long start = millis();
    // the startup delay: no request before it, as lwIP's SNTP holds its first one back
    uint64_t now = rw::uptime_ns();
    if (now < g_first_ns) {
        uint64_t wait_ms = (g_first_ns - now) / 1000000ull;
        if (wait_ms >= timeout_ms) {
            delay(timeout_ms);
            return false;
        }
        delay((uint32_t)wait_ms + 1);
    }
    for (int s = 0; s < 3 && !g_synced; s++) {
        if (!g_server[s][0]) continue;
        IPAddress ip;
        if (!WiFi.hostByName(g_server[s], ip)) continue;
        WiFiUDP udp;
        if (!udp.begin(50123)) continue;
        uint8_t pkt[48] = {0};
        pkt[0] = 0x23;   // no leap warning, version 4, mode 3 (client)
        udp.beginPacket(ip, 123);
        udp.write(pkt, sizeof pkt);
        udp.endPacket();
        while (millis() - start < timeout_ms) {
            int n = udp.parsePacket();
            if (n >= 48) {
                udp.read(pkt, sizeof pkt);
                if ((pkt[0] & 7) == 4 && pkt[1] != 0) {   // a server's reply, not a kiss-of-death
                    g_epoch = (double)be32(pkt + 40) - 2208988800.0 + be32(pkt + 44) / 4294967296.0;
                    g_at_ns = rw::uptime_ns();
                    g_synced = true;
                }
                break;
            }
            delay(10);
        }
        udp.stop();
    }
    return g_synced;
}

void servers(const char* a, const char* b, const char* c) {
    const char* in[3] = {a, b, c};
    for (int i = 0; i < 3; i++) {
        memset(g_server[i], 0, sizeof g_server[i]);
        if (in[i]) strncpy(g_server[i], in[i], sizeof g_server[i] - 1);
    }
    g_started = true;
    g_synced = false;
    g_first_ns = rw::uptime_ns() + (uint64_t)(esp_random() % 5000u) * 1000000ull;   /* LWIP_SNTP_STARTUP_DELAY: up to 5 s */
}
}  // namespace

void configTime(long gmtOffset_sec, int daylightOffset_sec, const char* server1, const char* server2, const char* server3) {
    g_offset = gmtOffset_sec + daylightOffset_sec;
    servers(server1 ? server1 : "pool.ntp.org", server2, server3);
}

void configTzTime(const char* tz, const char* server1, const char* server2, const char* server3) {
    (void)tz;   // the POSIX zone string is kept by the chip's newlib; here the clock is given as UTC
    g_offset = 0;
    servers(server1 ? server1 : "pool.ntp.org", server2, server3);
}

/* [fs] The chip's clock in seconds since 1970: the synced time, or (never synced) the time since boot, as a chip
 * whose clock was never set counts from the epoch. */
namespace rw {
time_t wall_clock() {
    if (g_synced) return (time_t)(g_epoch + (rw::uptime_ns() - g_at_ns) / 1e9 + g_offset);
    return (time_t)(rw::uptime_ns() / 1000000000ull);
}
}  // namespace rw

bool getLocalTime(struct tm* info, uint32_t ms) {
    if (!info) return false;
    if (!g_synced && g_started) query(ms);
    if (!g_synced) {
        if (!g_started) delay(ms);   // the chip's clock never becomes valid without a time source
        return false;
    }
    double now = g_epoch + (rw::uptime_ns() - g_at_ns) / 1e9 + g_offset;
    time_t t = (time_t)now;
    struct tm tmp;
    if (gmtime_s(&tmp, &t) != 0) return false;
    *info = tmp;
    return true;
}
