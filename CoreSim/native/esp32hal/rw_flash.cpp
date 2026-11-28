/*
 * [nvs] The chip's flash for what must outlive a restart: NVS's keys (Preferences, the saved Wi-Fi network) and
 * EEPROM's committed bytes, by key. The board keeps them (Esp32CoSimulation.Flash), not the sketch, so ESP.restart(),
 * a watchdog reset and deep sleep leave them as they were. A host without the store (a bare test) keeps them in this
 * process: for this boot only. Writing charges the time a flash write takes (an erase and a program, ~2 ms + 1 us/byte).
 */
#include "rw_internal.h"
#include <map>
#include <string>
#include <vector>
#include <string.h>

namespace rw {

namespace {
const int kFlashRead = 0x64;    // keep in sync with Esp32RadioOp.FlashRead
const int kFlashWrite = 0x65;   // Esp32RadioOp.FlashWrite
const int kFlashErase = 0x66;   // Esp32RadioOp.FlashErase
const int kKey = 48;

std::map<std::string, std::vector<uint8_t>>& local_store() {
    static std::map<std::string, std::vector<uint8_t>> store;
    return store;
}

void key_field(char (&k)[kKey], const char* key) {
    memset(k, 0, sizeof k);
    strncpy_s(k, sizeof k, key ? key : "", _TRUNCATE);
}
}  // namespace

int flash_read(const char* key, void* out, int cap) {
    char k[kKey];
    key_field(k, key);
    charge(cost(20000.0));
    int n = radio(kFlashRead, k, kKey, out, cap);
    if (n == RW_RADIO_UNSUPPORTED) {
        auto it = local_store().find(k);
        if (it == local_store().end()) return -1;
        int size = (int)it->second.size();
        if (out && cap > 0) memcpy(out, it->second.data(), (size_t)(size < cap ? size : cap));
        return size;
    }

    return n < 0 ? -1 : n;
}

bool flash_write(const char* key, const void* data, int len) {
    if (len < 0) return false;
    char k[kKey];
    key_field(k, key);
    charge(cost(2000000.0 + 1000.0 * len));
    std::vector<uint8_t> buf((size_t)kKey + (size_t)len);
    memcpy(buf.data(), k, kKey);
    if (len > 0) memcpy(buf.data() + kKey, data, (size_t)len);
    int rc = radio(kFlashWrite, buf.data(), (int)buf.size(), nullptr, 0);
    if (rc == RW_RADIO_UNSUPPORTED) {
        const uint8_t* p = static_cast<const uint8_t*>(data);
        local_store()[k] = std::vector<uint8_t>(p, p + len);
        return true;
    }

    return rc >= 0;
}

void flash_erase(const char* key) {
    char k[kKey];
    key_field(k, key);
    charge(cost(2000000.0));
    if (radio(kFlashErase, k, kKey, nullptr, 0) != RW_RADIO_UNSUPPORTED) return;
    auto& store = local_store();
    size_t n = strlen(k);
    if (n == 0 || k[n - 1] != '*') {
        store.erase(k);
        return;
    }

    std::string prefix(k, n - 1);
    for (auto it = store.begin(); it != store.end();) {
        if (it->first.compare(0, prefix.size(), prefix) == 0) it = store.erase(it);
        else ++it;
    }
}

}  // namespace rw
