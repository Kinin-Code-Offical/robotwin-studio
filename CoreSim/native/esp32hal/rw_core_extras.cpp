/* [ornek-uyum] The 3.x core's smaller pieces: std::function interrupts, ArduinoOTA's announcement, the objects of SD, SD_MMC and FFat. */
#include "ArduinoOTA.h"
#include "FFat.h"
#include "FunctionalInterrupt.h"
#include "SD.h"
#include "SD_MMC.h"
#include "rw_internal.h"

fs::SDFS SD;
fs::SDMMCFS SD_MMC;
fs::F_Fat FFat;
ArduinoOTAClass ArduinoOTA;

/* A pin's handler stays until another takes its place, as the core keeps it. */
static std::function<void(void)>* g_pin_functions[64];

void attachInterrupt(uint8_t pin, std::function<void(void)> intRoutine, int mode) {
    if (pin >= 64) return;
    detachInterrupt(pin);
    delete g_pin_functions[pin];
    g_pin_functions[pin] = new std::function<void(void)>(intRoutine);
    attachInterruptArg(pin, [](void* f) { (*static_cast<std::function<void(void)>*>(f))(); }, g_pin_functions[pin], mode);
}

void timerAttachInterrupt(hw_timer_t* timer, std::function<void(void)> userFunc) {
    timerAttachInterruptArg(timer, [](void* f) { (*static_cast<std::function<void(void)>*>(f))(); }, new std::function<void(void)>(userFunc));
}

void ArduinoOTAClass::begin() {
    if (_begun) return;
    if (!_hostname.length()) {
        char name[20];
        uint8_t mac[6];
        WiFi.macAddress(mac);
        snprintf(name, sizeof name, "esp32-%02x%02x%02x%02x%02x%02x", mac[0], mac[1], mac[2], mac[3], mac[4], mac[5]);
        _hostname = name;
    }

    if (_mdns) {
        MDNS.begin(_hostname.c_str());
        MDNS.enableArduino(_port, _auth);
    }

    _begun = true;
}

void ArduinoOTAClass::end() {
    if (_begun && _mdns) MDNS.end();
    _begun = false;
}

#if !defined(ROBOTWIN_RP2040) && !defined(ROBOTWIN_STM32)
/* loop()'s stack: a sketch may give its own figure (SET_LOOP_TASK_STACK_SIZE; weak in the core). */
size_t rw_default_loop_stack() { return 8192; }
#if defined(_MSC_VER)
#pragma comment(linker, "/alternatename:?getArduinoLoopTaskStackSize@@YA_KXZ=?rw_default_loop_stack@@YA_KXZ")
#else
size_t getArduinoLoopTaskStackSize() __attribute__((weak, alias("_Z21rw_default_loop_stackv")));
#endif

/* Bytes as C reads them, sixteen a line, with their characters beside them. */
void log_print_buf(const uint8_t* b, size_t len) {
    if (!b) return;
    for (size_t at = 0; at < len; at += 16) {
        char line[160];
        int n = len > 16 ? snprintf(line, sizeof line, "/* 0x%04X */ ", (unsigned)at) : 0;
        const size_t here = len - at < 16 ? len - at : 16;
        for (size_t i = 0; i < here; i++) n += snprintf(line + n, sizeof line - (size_t)n, i ? " 0x%02x," : "0x%02x,", b[at + i]);
        n += snprintf(line + n, sizeof line - (size_t)n, len > 16 ? "%*s    // " : "%*s // ", len > 16 ? (int)(16 - here) * 6 : 0, "");
        for (size_t i = 0; i < here; i++) line[n++] = b[at + i] >= 0x20 && b[at + i] < 0x80 ? (char)b[at + i] : '.';
        line[n] = 0;
        rw_printf("%s\n", line);
    }
}
#endif
