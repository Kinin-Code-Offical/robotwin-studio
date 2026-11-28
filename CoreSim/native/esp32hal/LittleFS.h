/*
 * RoboTwin ESP32 simulation - the core's LittleFS: a file system with directories on the flash's data partition
 * ([fs] rw_fs.cpp). A fresh chip's partition is not formatted: begin() fails unless it may format (formatOnFail), as
 * on the chip; a partition SPIFFS formatted does not mount as LittleFS either.
 */
#ifndef RW_LITTLEFS_H
#define RW_LITTLEFS_H
#include "FS.h"

namespace fs {
class LittleFSFS : public FS {
public:
    LittleFSFS();
    bool begin(bool formatOnFail = false, const char* basePath = "/littlefs", uint8_t maxOpenFiles = 10, const char* partitionLabel = "spiffs");
    bool format();
    size_t totalBytes();
    size_t usedBytes();
    void end();
};
}  // namespace fs

extern fs::LittleFSFS LittleFS;
using fs::LittleFSFS;

#endif
