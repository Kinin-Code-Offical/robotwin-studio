/*
 * RoboTwin ESP32 simulation - the core's firmware updater (Update.h), as over-the-air updaters (WiFiManager's page,
 * ArduinoOTA-like web forms) drive it: begin with the space it may take, write the image in pieces, end. The simulated
 * board has no second flash partition to boot from, so the image is checked the way the real updater checks it (its size
 * against the space, its first byte the ESP32 image magic 0xE9), counted and then dropped: a restart afterwards runs the
 * sketch that is in the simulation, which says so in the log.
 */
#ifndef RW_UPDATE_H
#define RW_UPDATE_H
#include <functional>
#include "Arduino.h"
#include "Print.h"

#define UPDATE_ERROR_OK (0)
#define UPDATE_ERROR_WRITE (1)
#define UPDATE_ERROR_ERASE (2)
#define UPDATE_ERROR_READ (3)
#define UPDATE_ERROR_SPACE (4)
#define UPDATE_ERROR_SIZE (5)
#define UPDATE_ERROR_STREAM (6)
#define UPDATE_ERROR_MD5 (7)
#define UPDATE_ERROR_MAGIC_BYTE (8)
#define UPDATE_ERROR_ACTIVATE (9)
#define UPDATE_ERROR_NO_PARTITION (10)
#define UPDATE_ERROR_BAD_ARGUMENT (11)
#define UPDATE_ERROR_ABORT (12)

#define UPDATE_SIZE_UNKNOWN 0xFFFFFFFF
#define U_FLASH 0
#define U_SPIFFS 100
#define U_AUTH 200
#define ESP_IMAGE_HEADER_MAGIC 0xE9

class UpdateClass {
public:
    typedef std::function<void(size_t, size_t)> THandlerFunction_Progress;

    bool begin(size_t size = UPDATE_SIZE_UNKNOWN, int command = U_FLASH, int ledPin = -1, uint8_t ledOn = LOW, const char* label = NULL) {
        (void)ledPin;
        (void)ledOn;
        (void)label;
        if (_running) abort();
        _error = UPDATE_ERROR_OK;
        if (size == 0) return fail(UPDATE_ERROR_SIZE);
        if (command != U_FLASH && command != U_SPIFFS) return fail(UPDATE_ERROR_BAD_ARGUMENT);
        const size_t space = 1310720u;   // the default partition table's app slot
        if (size != UPDATE_SIZE_UNKNOWN && size > space) return fail(UPDATE_ERROR_SPACE);
        _size = size == UPDATE_SIZE_UNKNOWN ? space : size;
        _command = command;
        _progress = 0;
        _running = true;
        if (_onProgress) _onProgress(0, _size);
        return true;
    }

    size_t write(uint8_t* data, size_t len) {
        if (!_running || hasError()) return 0;
        if (_progress == 0 && _command == U_FLASH && len > 0 && data[0] != ESP_IMAGE_HEADER_MAGIC) {
            fail(UPDATE_ERROR_MAGIC_BYTE);
            return 0;
        }

        if (_progress + len > _size) {
            fail(UPDATE_ERROR_SPACE);
            return 0;
        }

        _progress += len;
        if (_onProgress) _onProgress(_progress, _size);
        return len;
    }

    size_t writeStream(Stream& data) {
        size_t total = 0;
        uint8_t buf[512];
        while (data.available()) {
            size_t n = data.readBytes(buf, sizeof buf);
            if (n == 0 || write(buf, n) != n) break;
            total += n;
        }

        return total;
    }

    bool end(bool evenIfRemaining = false) {
        if (!_running) return false;
        _running = false;
        if (hasError()) return false;
        if (!evenIfRemaining && _progress != _size) return fail(UPDATE_ERROR_ABORT);
        _done = true;
        return true;
    }

    void abort() {
        _running = false;
        if (!hasError()) _error = UPDATE_ERROR_ABORT;
    }

    void printError(Print& out) { out.println(errorString()); }
    const char* errorString() {
        static const char* const text[] = {"No Error", "Flash Write Failed", "Flash Erase Failed", "Flash Read Failed", "Not Enough Space", "Bad Size Given",
                                           "Stream Read Timeout", "MD5 Check Failed", "Wrong Magic Byte", "Could Not Activate The Firmware", "Partition Could Not be Found",
                                           "Bad Argument", "Aborted"};
        return _error < sizeof text / sizeof text[0] ? text[_error] : "UNKNOWN";
    }

    bool hasError() { return _error != UPDATE_ERROR_OK; }
    bool isRunning() { return _running; }
    bool isFinished() { return _done; }
    size_t size() { return _size; }
    size_t progress() { return _progress; }
    size_t remaining() { return _size - _progress; }
    uint8_t getError() { return _error; }
    void clearError() { _error = UPDATE_ERROR_OK; }
    UpdateClass& onProgress(THandlerFunction_Progress fn) {
        _onProgress = fn;
        return *this;
    }

    bool setMD5(const char* expected_md5) {
        (void)expected_md5;
        return true;
    }

    bool canRollBack() { return false; }
    bool rollBack() { return false; }

private:
    bool fail(uint8_t error) {
        _error = error;
        _running = false;
        return false;
    }

    size_t _size = 0, _progress = 0;
    int _command = U_FLASH;
    uint8_t _error = UPDATE_ERROR_OK;
    bool _running = false, _done = false;
    THandlerFunction_Progress _onProgress;
};

extern UpdateClass Update;

#endif
