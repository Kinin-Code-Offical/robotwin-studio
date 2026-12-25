/* RoboTwin ESP32 simulation - the core's HashBuilder.h: what MD5Builder, SHA1Builder and the SHA-2 and SHA-3 ones share (rw_hash.cpp). */
#pragma once
#include "HEXBuilder.h"

class HashBuilder : public HEXBuilder {
public:
    virtual ~HashBuilder() {}
    virtual void begin() = 0;
    virtual void add(const uint8_t* data, size_t len) = 0;
    void add(const char* data) { add((const uint8_t*)data, strlen(data)); }
    void add(String data) { add((const uint8_t*)data.c_str(), data.length()); }
    void addHexString(const char* data);
    void addHexString(String data) { addHexString(data.c_str()); }
    virtual bool addStream(Stream& stream, const size_t maxLen);
    virtual void calculate() = 0;
    virtual void getBytes(uint8_t* output) = 0;
    virtual void getChars(char* output);
    virtual String toString();
    virtual size_t getHashSize() const = 0;
    virtual size_t getBlockSize() const { return 0; }
};
