/*
 * [uyku-bellegi] The RTC memory: the variables marked RTC_DATA_ATTR and RTC_NOINIT_ATTR (esp_attr.h) are two sections of the
 * sketch's program. When the chip goes to sleep or restarts their bytes go to the host (RW_RADIO_RTC_SAVE), which hands them
 * back to the next start in the environment (RW_RTC: base64 of the first, a comma, base64 of the second; a part is left out
 * when that start does not keep it). They are put back before the sketch's static objects are built, as on the chip, where
 * nothing touches the memory after a wake but the program itself: an object there is built anew at every start.
 */
#include "rw_internal.h"
#include "esp_attr.h"
#include <string.h>
#include <vector>

#ifdef _WIN32
extern "C" __declspec(dllimport) unsigned long __stdcall GetEnvironmentVariableA(const char* name, char* buffer, unsigned long size);

#pragma section(".rtcdat$a", read, write)
#pragma section(".rtcdat$z", read, write)
#pragma section(".rtcnoi$a", read, write)
#pragma section(".rtcnoi$z", read, write)
extern "C" {
__declspec(allocate(".rtcdat$a")) uint64_t rw_rtc_data_first = 0;
__declspec(allocate(".rtcdat$z")) uint64_t rw_rtc_data_last = 0;
__declspec(allocate(".rtcnoi$a")) uint64_t rw_rtc_noinit_first = 0;
__declspec(allocate(".rtcnoi$z")) uint64_t rw_rtc_noinit_last = 0;
}
#else
#include <unistd.h>
/* one variable of each, so that the linker makes both sections' bounds whatever the sketch has */
RTC_DATA_ATTR __attribute__((used)) uint64_t rw_rtc_data_first = 0;
RTC_NOINIT_ATTR __attribute__((used)) uint64_t rw_rtc_noinit_first = 0;
extern "C" uint8_t __start_rw_rtc_data[], __stop_rw_rtc_data[], __start_rw_rtc_noinit[], __stop_rw_rtc_noinit[];
#endif

namespace {
struct Range {
    uint8_t* at;
    size_t size;
};

#ifdef _WIN32
Range between(uint64_t* first, uint64_t* last) {
    uint8_t* from = reinterpret_cast<uint8_t*>(first + 1);
    return Range{from, (size_t)(reinterpret_cast<uint8_t*>(last) - from)};
}
Range data() { return between(&rw_rtc_data_first, &rw_rtc_data_last); }
Range noinit() { return between(&rw_rtc_noinit_first, &rw_rtc_noinit_last); }

std::vector<char> kept() {
    unsigned long n = GetEnvironmentVariableA("RW_RTC", nullptr, 0);
    std::vector<char> text(n + 1, 0);
    if (n) GetEnvironmentVariableA("RW_RTC", text.data(), n);
    return text;
}
#else
Range data() { return Range{__start_rw_rtc_data, (size_t)(__stop_rw_rtc_data - __start_rw_rtc_data)}; }
Range noinit() { return Range{__start_rw_rtc_noinit, (size_t)(__stop_rw_rtc_noinit - __start_rw_rtc_noinit)}; }

std::vector<char> kept() {
    std::vector<char> text(1, 0);
    for (char** e = environ; e && *e; e++)
        if (strncmp(*e, "RW_RTC=", 7) == 0) text.assign(*e + 7, *e + strlen(*e) + 1);
    return text;
}
#endif

int digit(char c) {
    if (c >= 'A' && c <= 'Z') return c - 'A';
    if (c >= 'a' && c <= 'z') return c - 'a' + 26;
    if (c >= '0' && c <= '9') return c - '0' + 52;
    return c == '+' ? 62 : c == '/' ? 63 : -1;
}

/* the base64 up to a comma or the end, into the range when it is as long as the range is */
bool put_back(const char*& p, Range to) {
    std::vector<uint8_t> bytes;
    uint32_t bits = 0;
    int have = 0;
    for (; *p && *p != ','; p++) {
        int d = digit(*p);
        if (d < 0) continue;
        bits = bits << 6 | (uint32_t)d;
        have += 6;
        if (have < 8) continue;
        have -= 8;
        bytes.push_back((uint8_t)(bits >> have));
    }

    if (*p == ',') p++;
    if (bytes.size() != to.size || to.size == 0) return false;
    memcpy(to.at, bytes.data(), to.size);
    return true;
}

struct Start {
    Start() {
        std::vector<char> text = kept();
        const char* p = text.data();
        put_back(p, data());
        Range r = noinit();
        if (put_back(p, r)) return;
        uint32_t x = 0x9E3779B9u;   // a power-on: the memory's own pattern
        for (size_t i = 0; i < r.size; i++) {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            r.at[i] = (uint8_t)(x >> 11);
        }
    }
};

#ifdef _MSC_VER
#pragma warning(disable : 4074)   // before the sketch's own objects, on purpose
#pragma init_seg(compiler)
Start g_start;
#else
Start g_start __attribute__((init_priority(101)));
#endif
}  // namespace

namespace rw {
void rtc_save() {
    Range d = data(), n = noinit();
    std::vector<uint8_t> out(8 + d.size + n.size);
    uint32_t sizes[2] = {(uint32_t)d.size, (uint32_t)n.size};
    memcpy(out.data(), sizes, 8);
    if (d.size) memcpy(out.data() + 8, d.at, d.size);
    if (n.size) memcpy(out.data() + 8 + d.size, n.at, n.size);
    radio(RW_RADIO_RTC_SAVE, out.data(), (int)out.size(), nullptr, 0);
}
}  // namespace rw
