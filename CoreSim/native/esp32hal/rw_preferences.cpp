/*
 * [nvs] Preferences over the board's flash (rw_flash.cpp): each key is stored as "nvs/<namespace>/<key>", its NVS type
 * first, then the value. The log lines are the core's ([E][Preferences.cpp]) for the mistakes it reports.
 */
#include "Preferences.h"
#include "rw_internal.h"
#include <string.h>

namespace {
const size_t kMaxValue = 4000;   // what one request to the board's store carries; NVS's own blobs reach further
const size_t kEntries = 630;     // the default NVS partition (20 KiB, 5 pages of 126 entries, one kept free)

void log_error(const char* what, const char* key) {
    rw::log(RW_LOG_ERROR, "[%6lu][E][Preferences.cpp] %s: %s", (unsigned long)(rw::uptime_ns() / 1000000ull), what, key ? key : "");
}
}  // namespace

bool Preferences::begin(const char* name, bool readOnly, const char*) {
    if (_started) return false;
    if (!name || !*name || strlen(name) > 15) {
        log_error("nvs_open failed", name);
        return false;
    }

    strncpy_s(_name, sizeof _name, name, _TRUNCATE);
    _readOnly = readOnly;
    _started = true;
    rw::charge(rw::cost(50000.0));
    return true;
}

void Preferences::end() { _started = false; }

bool Preferences::flashKey(const char* key, char* out) const {
    if (!_started || !key || !*key || strlen(key) > 15) return false;
    strcpy_s(out, 48, "nvs/");
    strcat_s(out, 48, _name);
    strcat_s(out, 48, "/");
    strcat_s(out, 48, key);
    return true;
}

bool Preferences::clear() {
    if (!_started || _readOnly) return false;
    char prefix[48];
    strcpy_s(prefix, sizeof prefix, "nvs/");
    strcat_s(prefix, sizeof prefix, _name);
    strcat_s(prefix, sizeof prefix, "/*");
    rw::flash_erase(prefix);
    return true;
}

bool Preferences::remove(const char* key) {
    char k[48];
    if (_readOnly || !flashKey(key, k)) return false;
    if (rw::flash_read(k, nullptr, 0) < 0) return false;
    rw::flash_erase(k);
    return true;
}

size_t Preferences::put(const char* key, PreferenceType type, const void* value, size_t len) {
    char k[48];
    if (!_started || _readOnly) {
        log_error(_readOnly ? "nvs_set fail (read only)" : "nvs_set fail (not begun)", key);
        return 0;
    }

    if (!flashKey(key, k)) {
        log_error("nvs_set fail (key)", key);
        return 0;
    }

    if (len > kMaxValue || (len > 0 && !value)) return 0;
    uint8_t buf[1 + kMaxValue];
    buf[0] = (uint8_t)type;
    if (len > 0) memcpy(buf + 1, value, len);
    return rw::flash_write(k, buf, (int)(len + 1)) ? len : 0;
}

int Preferences::get(const char* key, PreferenceType type, void* out, size_t cap) {
    char k[48];
    if (!flashKey(key, k)) return -1;
    static uint8_t buf[1 + kMaxValue];
    int n = rw::flash_read(k, buf, (int)sizeof buf);
    if (n < 1 || buf[0] != (uint8_t)type) return -1;   // none, or written as another type (nvs_get_* fails)
    size_t len = (size_t)n - 1;
    if (out && cap > 0) memcpy(out, buf + 1, len < cap ? len : cap);
    return (int)len;
}

size_t Preferences::putString(const char* key, const char* value) {
    if (!value) return 0;
    size_t len = strlen(value);
    return put(key, PT_STR, value, len + 1) ? len : 0;   // stored with its terminator, as nvs_set_str does
}

bool Preferences::isKey(const char* key) { return getType(key) != PT_INVALID; }

PreferenceType Preferences::getType(const char* key) {
    char k[48];
    if (!flashKey(key, k)) return PT_INVALID;
    uint8_t first[1 + kMaxValue];
    int n = rw::flash_read(k, first, (int)sizeof first);
    return n >= 1 && first[0] < (uint8_t)PT_INVALID ? (PreferenceType)first[0] : PT_INVALID;
}

size_t Preferences::getString(const char* key, char* value, size_t maxLen) {
    static char buf[kMaxValue];
    int n = get(key, PT_STR, buf, sizeof buf);
    if (n < 1) return 0;
    if (value) {
        if ((size_t)n > maxLen) {
            log_error("nvs_get_str fail (buffer too small)", key);
            return 0;
        }

        memcpy(value, buf, (size_t)n);
    }

    return (size_t)n;   // with the terminator, as nvs_get_str gives it
}

String Preferences::getString(const char* key, String defaultValue) {
    static char buf[kMaxValue];
    int n = get(key, PT_STR, buf, sizeof buf);
    if (n < 1) return defaultValue;
    buf[n - 1] = 0;
    return String(buf);
}

size_t Preferences::getBytesLength(const char* key) {
    int n = get(key, PT_BLOB, nullptr, 0);
    return n < 0 ? 0 : (size_t)n;
}

size_t Preferences::getBytes(const char* key, void* buf, size_t maxLen) {
    size_t len = getBytesLength(key);
    if (len == 0 || !buf) return 0;
    if (len > maxLen) {
        log_error("nvs_get_blob fail (buffer too small)", key);
        return 0;
    }

    get(key, PT_BLOB, buf, maxLen);
    return len;
}

size_t Preferences::freeEntries() { return kEntries; }

/* [nvs] nvs_flash.h */
#include "nvs_flash.h"
extern "C" esp_err_t nvs_flash_init(void) { return ESP_OK; }
extern "C" esp_err_t nvs_flash_deinit(void) { return ESP_OK; }
extern "C" esp_err_t nvs_flash_erase(void) {
    rw::flash_erase("nvs/*");
    return ESP_OK;
}
