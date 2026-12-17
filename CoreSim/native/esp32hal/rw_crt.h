/* [esp32-linux] The bounded string calls of MSVC's C library that the HAL uses, for the C libraries without them.
   Not for sketches. */
#ifndef RW_CRT_H
#define RW_CRT_H
#ifndef _WIN32
#include <stddef.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

#define _TRUNCATE ((size_t)-1)

static inline int strncpy_s(char* to, size_t size, const char* from, size_t count) {
    if (!to || size == 0) return 22;
    size_t n = from ? strnlen(from, count < size ? count : size) : 0;
    if (n >= size) n = size - 1;
    if (n) memcpy(to, from, n);
    to[n] = 0;
    return 0;
}

static inline int strcpy_s(char* to, size_t size, const char* from) { return strncpy_s(to, size, from, _TRUNCATE); }

static inline int strcat_s(char* to, size_t size, const char* from) {
    size_t at = strnlen(to, size);
    return at >= size ? 22 : strncpy_s(to + at, size - at, from, _TRUNCATE);
}

static inline int gmtime_s(struct tm* to, const time_t* from) { return gmtime_r(from, to) ? 0 : 22; }
#endif
#endif /* RW_CRT_H */
