/* RoboTwin ESP32 simulation - the core's HMACBuilder.h: a hash with a key (RFC 2104) over any of the builders. */
#pragma once
#include "HashBuilder.h"

class HMACBuilder : public HashBuilder {
public:
    using HashBuilder::add;
    /* `hash` stays the caller's; a block size of 0 is the hash's own */
    HMACBuilder(HashBuilder* hash = nullptr, size_t blockSize = 0) { setHashAlgorithm(hash, blockSize); }
    void setHashAlgorithm(HashBuilder* hash, size_t blockSize = 0) {
        _block = blockSize ? blockSize : hash ? hash->getBlockSize() : 0;
        _hash = _block > 0 && _block <= sizeof _key ? hash : nullptr;
    }
    void setKey(const uint8_t* key, size_t keyLen);
    void setKey(const char* key) { setKey((const uint8_t*)key, strlen(key)); }
    void setKey(String key) { setKey((const uint8_t*)key.c_str(), key.length()); }
    void begin() override;
    void add(const uint8_t* data, size_t len) override { if (_hash) _hash->add(data, len); }
    void calculate() override;
    void getBytes(uint8_t* output) override { memcpy(output, _out, getHashSize()); }
    size_t getHashSize() const override { return _hash ? _hash->getHashSize() : 0; }
    size_t getBlockSize() const override { return _block; }

private:
    void pad(uint8_t with);
    HashBuilder* _hash = nullptr;
    size_t _block = 0;
    uint8_t _key[144] = {0};
    uint8_t _out[64] = {0};   /* its own: the hash may go on to other work */
};
