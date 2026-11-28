/*
 * RoboTwin ESP32 simulation - the core's file system API (FS.h): fs::FS and fs::File, as LittleFS and SPIFFS give them
 * ([fs] rw_fs.cpp). The files live in the board's flash (Esp32CoSimulation.Flash), so they outlive ESP.restart(), a
 * watchdog reset and deep sleep, as on the chip; a write reaches the flash when the file is flushed or closed.
 */
#ifndef RW_FS_H
#define RW_FS_H
#include <memory>
#include <time.h>
#include "Arduino.h"

#define FILE_READ "r"
#define FILE_WRITE "w"
#define FILE_APPEND "a"

namespace fs {

enum SeekMode { SeekSet = 0, SeekCur = 1, SeekEnd = 2 };

class Volume;       /* a partition of the flash, mounted as LittleFS or SPIFFS (rw_fs.cpp) */
struct FileState;   /* an open file or directory, shared by the copies of a File */

class File : public Stream {
public:
    File() {}
    explicit File(std::shared_ptr<FileState> state) : _s(state) {}

    size_t write(uint8_t c) override { return write(&c, 1); }
    size_t write(const uint8_t* buf, size_t size) override;
    using Print::write;
    int available() override;
    int read() override;
    int peek() override;
    void flush() override;
    size_t read(uint8_t* buf, size_t size);
    size_t readBytes(char* buffer, size_t length) { return read((uint8_t*)buffer, length); }
    bool seek(uint32_t pos, SeekMode mode);
    bool seek(uint32_t pos) { return seek(pos, SeekSet); }
    size_t position() const;
    size_t size() const;
    bool setBufferSize(size_t) { return true; }
    void close();
    operator bool() const;
    time_t getLastWrite();
    const char* path() const;
    const char* name() const;

    boolean isDirectory(void);
    File openNextFile(const char* mode = FILE_READ);
    String getNextFileName(void);
    String getNextFileName(bool* isDir);
    void rewindDirectory(void);

private:
    std::shared_ptr<FileState> _s;
};

class FS {
public:
    explicit FS(Volume* volume) : _v(volume) {}

    File open(const char* path, const char* mode = FILE_READ, const bool create = false);
    File open(const String& path, const char* mode = FILE_READ, const bool create = false) { return open(path.c_str(), mode, create); }
    bool exists(const char* path);
    bool exists(const String& path) { return exists(path.c_str()); }
    bool remove(const char* path);
    bool remove(const String& path) { return remove(path.c_str()); }
    bool rename(const char* pathFrom, const char* pathTo);
    bool rename(const String& pathFrom, const String& pathTo) { return rename(pathFrom.c_str(), pathTo.c_str()); }
    bool mkdir(const char* path);
    bool mkdir(const String& path) { return mkdir(path.c_str()); }
    bool rmdir(const char* path);
    bool rmdir(const String& path) { return rmdir(path.c_str()); }
    const char* mountpoint();

protected:
    Volume* _v;
};

}  // namespace fs

using fs::File;
using fs::FS;
using fs::SeekCur;
using fs::SeekEnd;
using fs::SeekMode;
using fs::SeekSet;

#endif
