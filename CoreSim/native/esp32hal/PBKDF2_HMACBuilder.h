/* RoboTwin ESP32 simulation - the core's PBKDF2_HMACBuilder.h: a key out of a password (RFC 8018). */
#pragma once
#include <vector>
#include "HMACBuilder.h"

class PBKDF2_HMACBuilder : public HashBuilder {
public:
    PBKDF2_HMACBuilder(HashBuilder* hash, String password = "", String salt = "", uint32_t iterations = 10000)
        : _hash(hash), _password(password), _salt((const uint8_t*)salt.c_str(), (const uint8_t*)salt.c_str() + salt.length()), _iterations(iterations) {}
    void setPassword(String password) { _password = password; }
    void setPassword(const char* password) { _password = password; }
    void setPassword(const uint8_t* password, size_t len) { _password = String((const char*)password, (unsigned)len); }
    void setSalt(const uint8_t* salt, size_t len) { _salt.assign(salt, salt + len); }
    void setSalt(String salt) { setSalt((const uint8_t*)salt.c_str(), salt.length()); }
    void setSalt(const char* salt) { setSalt((const uint8_t*)salt, strlen(salt)); }
    void setIterations(uint32_t iterations) { _iterations = iterations; }
    void setHashAlgorithm(HashBuilder* hash) { _hash = hash; }
    void begin() override {}
    void add(const uint8_t*, size_t) override {}
    void calculate() override;
    void getBytes(uint8_t* output) override { memcpy(output, _out.data(), _out.size()); }
    String toString() override { return bytes2hex(_out.data(), _out.size()); }
    void getChars(char* output) override { bytes2hex(output, _out.size() * 2 + 1, _out.data(), _out.size()); }
    size_t getHashSize() const override { return _hash ? _hash->getHashSize() : 0; }
    static bool isHexString(const char* str, size_t len) { return HEXBuilder::isHexString(str, len); }

private:
    HashBuilder* _hash;
    String _password;
    std::vector<uint8_t> _salt, _out;
    uint32_t _iterations;
};
