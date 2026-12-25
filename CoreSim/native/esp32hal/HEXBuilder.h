/* RoboTwin ESP32 simulation - the core's HEXBuilder.h: bytes to hexadecimal digits and back (rw_hash.cpp). */
#pragma once
#include "Stream.h"
#include "WString.h"

class HEXBuilder {
public:
    static size_t hex2bytes(unsigned char* out, size_t maxlen, const char* in);
    static size_t hex2bytes(unsigned char* out, size_t maxlen, String& in) { return hex2bytes(out, maxlen, in.c_str()); }
    static String bytes2hex(const unsigned char* in, size_t len);
    static size_t bytes2hex(char* out, size_t maxlen, const unsigned char* in, size_t len);
    static bool isHexString(const char* str, size_t len);
    static bool isHexString(String str) { return isHexString(str.c_str(), str.length()); }
};
