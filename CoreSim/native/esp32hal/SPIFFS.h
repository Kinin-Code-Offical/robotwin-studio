/*
 * RoboTwin ESP32 simulation - the core's SPIFFS: a flat file system on the flash's data partition ([fs] rw_fs.cpp):
 * names of at most 31 characters, no directories of its own (a '/' is part of a name). A fresh partition is not
 * formatted: begin() fails unless it may format, as on the chip.
 */
#ifndef RW_SPIFFS_H
#define RW_SPIFFS_H
#include "FS.h"

namespace fs {
class SPIFFSFS : public FS {
public:
    SPIFFSFS();
    bool begin(bool formatOnFail = false, const char* basePath = "/spiffs", uint8_t maxOpenFiles = 10, const char* partitionLabel = NULL);
    bool format();
    size_t totalBytes();
    size_t usedBytes();
    void end();
};
}  // namespace fs

extern fs::SPIFFSFS SPIFFS;
using fs::SPIFFSFS;

#endif
