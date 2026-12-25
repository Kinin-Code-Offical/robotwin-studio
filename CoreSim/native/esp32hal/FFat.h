/* RoboTwin ESP32 simulation - the core's FFat.h: a FAT partition of the flash. Arduino-ESP32's default partition table has none, so begin() finds nothing, as on a board with it. */
#pragma once
#include "FS.h"

namespace fs {
class F_Fat : public FS {
public:
    F_Fat() : FS(nullptr) {}
    bool begin(bool = false, const char* = "/ffat", uint8_t = 10, const char* = "ffat") {
        log_e("No FAT partition found with label %s", "ffat");
        return false;
    }
    bool format(bool = false, char* = (char*)"ffat") { return false; }
    size_t totalBytes() { return 0; }
    size_t usedBytes() { return 0; }
    size_t freeBytes() { return 0; }
    void end() {}
};
}  // namespace fs

extern fs::F_Fat FFat;
using fs::F_Fat;
