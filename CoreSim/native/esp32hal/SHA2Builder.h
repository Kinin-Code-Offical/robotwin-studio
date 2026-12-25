/* RoboTwin ESP32 simulation - the core's SHA2Builder.h: SHA-224, -256, -384 and -512 (FIPS 180-4; rw_hash.cpp). */
#pragma once
#include "HashBuilder.h"

#define SHA2_224_HASH_SIZE 28
#define SHA2_256_HASH_SIZE 32
#define SHA2_384_HASH_SIZE 48
#define SHA2_512_HASH_SIZE 64

class SHA2Builder : public HashBuilder {
public:
    using HashBuilder::add;
    SHA2Builder(size_t hash_size = SHA2_256_HASH_SIZE) : _size(hash_size), _block(hash_size > 32 ? 128 : 64) {}
    void begin() override;
    void add(const uint8_t* data, size_t len) override;
    void calculate() override;
    void getBytes(uint8_t* output) override;
    size_t getHashSize() const override { return _size; }
    size_t getBlockSize() const override { return _block; }

private:
    void block(const uint8_t* p);
    size_t _size, _block;
    uint64_t _h[8] = {0}, _length = 0;
    uint8_t _part[128], _out[64] = {0};
};

class SHA224Builder : public SHA2Builder { public: SHA224Builder() : SHA2Builder(SHA2_224_HASH_SIZE) {} };
class SHA256Builder : public SHA2Builder { public: SHA256Builder() : SHA2Builder(SHA2_256_HASH_SIZE) {} };
class SHA384Builder : public SHA2Builder { public: SHA384Builder() : SHA2Builder(SHA2_384_HASH_SIZE) {} };
class SHA512Builder : public SHA2Builder { public: SHA512Builder() : SHA2Builder(SHA2_512_HASH_SIZE) {} };
