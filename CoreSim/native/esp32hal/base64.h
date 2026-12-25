/* RoboTwin ESP32 simulation - the core's base64.h (RFC 4648, padded, without line breaks; rw_hash.cpp). */
#pragma once
#include "WString.h"

class base64 {
public:
    static String encode(const uint8_t* data, size_t length);
    static String encode(const String& text) { return encode((const uint8_t*)text.c_str(), text.length()); }
    static String decode(const char* data, size_t length);
    static String decode(const String& text) { return decode(text.c_str(), text.length()); }
};
