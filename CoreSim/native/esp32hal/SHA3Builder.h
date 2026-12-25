/* RoboTwin ESP32 simulation - the core's SHA3Builder.h: SHA3-224, -256, -384 and -512 (FIPS 202; rw_hash.cpp). */
#pragma once
#include "HashBuilder.h"

#define SHA3_224_HASH_SIZE 28
#define SHA3_256_HASH_SIZE 32
#define SHA3_384_HASH_SIZE 48
#define SHA3_512_HASH_SIZE 64

class SHA3Builder : public HashBuilder {
public:
    using HashBuilder::add;
    SHA3Builder(size_t hash_size = SHA3_256_HASH_SIZE) : _size(hash_size), _rate(200 - 2 * hash_size) {}
    void begin() override;
    void add(const uint8_t* data, size_t len) override;
    void calculate() override;
    void getBytes(uint8_t* output) override;
    size_t getHashSize() const override { return _size; }
    size_t getBlockSize() const override { return _rate; }

private:
    void permute();
    size_t _size, _rate, _at = 0;
    uint64_t _s[25] = {0};
    uint8_t _out[64] = {0};
};

class SHA3_224Builder : public SHA3Builder { public: SHA3_224Builder() : SHA3Builder(SHA3_224_HASH_SIZE) {} };
class SHA3_256Builder : public SHA3Builder { public: SHA3_256Builder() : SHA3Builder(SHA3_256_HASH_SIZE) {} };
class SHA3_384Builder : public SHA3Builder { public: SHA3_384Builder() : SHA3Builder(SHA3_384_HASH_SIZE) {} };
class SHA3_512Builder : public SHA3Builder { public: SHA3_512Builder() : SHA3Builder(SHA3_512_HASH_SIZE) {} };
