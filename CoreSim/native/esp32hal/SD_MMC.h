/* RoboTwin ESP32 simulation - the core's SD_MMC.h: an SD card on the SDMMC slot. No part of the library is a card, so begin() finds none, as on a board without one. */
#pragma once
#include "FS.h"
#include "sd_defines.h"

namespace fs {
class SDMMCFS : public FS {
public:
    SDMMCFS() : FS(nullptr) {}
    bool setPins(int, int, int) { return true; }
    bool setPins(int, int, int, int, int, int) { return true; }
    bool begin(const char* = "/sdcard", bool = false, bool = false, int = 20000, uint8_t = 5) {
        log_e("Card Mount Failed");
        return false;
    }
    void end() {}
    sdcard_type_t cardType() { return CARD_NONE; }
    uint64_t cardSize() { return 0; }
    size_t numSectors() { return 0; }
    size_t sectorSize() { return 0; }
    uint64_t totalBytes() { return 0; }
    uint64_t usedBytes() { return 0; }
};
}  // namespace fs

extern fs::SDMMCFS SD_MMC;
using fs::SDMMCFS;
