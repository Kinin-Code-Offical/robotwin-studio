/* RoboTwin ESP32 simulation - the core's StreamString: a String that is written and read as a stream. */
#pragma once
#include "Stream.h"
#include "WString.h"

class StreamString : public Stream, public String {
public:
    size_t write(const uint8_t* buffer, size_t size) override {
        return size && concat((const char*)buffer, (unsigned int)size) ? size : 0;
    }
    size_t write(uint8_t data) override { return concat((char)data) ? 1 : 0; }
    using Print::write;
    int available() override { return (int)length(); }
    int read() override {
        if (!length()) return -1;
        const char c = charAt(0);
        remove(0, 1);
        return (uint8_t)c;
    }
    int peek() override { return length() ? (uint8_t)charAt(0) : -1; }
    void flush() override {}
};
