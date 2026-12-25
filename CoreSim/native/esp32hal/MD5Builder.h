/* RoboTwin ESP32 simulation - the core's MD5Builder.h (RFC 1321; rw_hash.cpp). */
#pragma once
#include "HashBuilder.h"

class MD5Builder : public HashBuilder {
public:
    using HashBuilder::add;
    void begin() override;
    void add(const uint8_t* data, size_t len) override;
    void calculate() override;
    void getBytes(uint8_t* output) override;
    size_t getHashSize() const override { return 16; }
    size_t getBlockSize() const override { return 64; }

private:
    void block(const uint8_t* p);
    uint32_t _h[4] = {0};
    uint64_t _length = 0;
    uint8_t _part[64], _out[16] = {0};
};
