/* The C library's <sys/time.h> on the simulated chip's clock (rw_clock.cpp); Linux has the header itself. */
#ifndef RW_SYS_TIME_H
#define RW_SYS_TIME_H
#ifndef _WIN32
#include_next <sys/time.h>
#else
#include <time.h>

typedef long suseconds_t;
struct timeval {
    time_t tv_sec;
    suseconds_t tv_usec;
};
struct timezone {
    int tz_minuteswest;
    int tz_dsttime;
};
typedef int clockid_t;
#define CLOCK_REALTIME ((clockid_t)1)
#define CLOCK_MONOTONIC ((clockid_t)4)
#define CLOCK_BOOTTIME CLOCK_MONOTONIC

#ifdef __cplusplus
extern "C" {
#endif
int gettimeofday(struct timeval* tv, void* tz);
int settimeofday(const struct timeval* tv, const struct timezone* tz);
int clock_gettime(clockid_t clock_id, struct timespec* tp);
int clock_settime(clockid_t clock_id, const struct timespec* tp);
struct tm* localtime_r(const time_t* t, struct tm* result);
struct tm* gmtime_r(const time_t* t, struct tm* result);
char* asctime_r(const struct tm* tm, char* buf);
char* ctime_r(const time_t* t, char* buf);
char* strptime(const char* text, const char* format, struct tm* tm);
int setenv(const char* name, const char* value, int overwrite);
int unsetenv(const char* name);
#ifdef __cplusplus
}
#endif

#ifndef timerclear
#define timerclear(tvp) ((tvp)->tv_sec = (tvp)->tv_usec = 0)
#define timerisset(tvp) ((tvp)->tv_sec || (tvp)->tv_usec)
#endif
#endif
#endif
