/* RoboTwin ESP32 simulation - the core's StringUtils.h: 64-bit numbers in decimal. */
#pragma once
#include <stdint.h>
#include <stdio.h>
#include "WString.h"

inline char* u64_to_str(uint64_t value, char* buffer) {
    snprintf(buffer, 21, "%llu", (unsigned long long)value);
    return buffer;
}
inline char* i64_to_str(int64_t value, char* buffer) {
    snprintf(buffer, 21, "%lld", (long long)value);
    return buffer;
}
inline String u64_to_String(uint64_t value) {
    char text[24];
    return String(u64_to_str(value, text));
}
inline String i64_to_String(int64_t value) {
    char text[24];
    return String(i64_to_str(value, text));
}
