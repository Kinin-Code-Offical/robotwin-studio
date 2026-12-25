/* RoboTwin ESP32 simulation - the core's SD.h: an SD card on the SPI bus. No part of the library is a card, so begin() finds none, as on a board without one. */
#pragma once
#include "FS.h"
#include "SPI.h"
#include "sd_defines.h"

namespace fs {
class SDFS : public FS {
public:
    SDFS() : FS(nullptr) {}
    bool begin(uint8_t = 5, SPIClass& = SPI, uint32_t = 4000000, const char* = "/sd", uint8_t = 5, bool = false) {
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

extern fs::SDFS SD;
using fs::SDFS;
