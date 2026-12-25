/* RoboTwin ESP32 simulation - the core's SHA1Builder.h (FIPS 180-4; rw_hash.cpp). */
#pragma once
#include "HashBuilder.h"

#define SHA1_HASH_SIZE 20

class SHA1Builder : public HashBuilder {
public:
    using HashBuilder::add;
    void begin() override;
    void add(const uint8_t* data, size_t len) override;
    void calculate() override;
    void getBytes(uint8_t* output) override;
    size_t getHashSize() const override { return SHA1_HASH_SIZE; }
    size_t getBlockSize() const override { return 64; }

private:
    void block(const uint8_t* p);
    uint32_t _h[5] = {0};
    uint64_t _length = 0;
    uint8_t _part[64], _out[20] = {0};
};
