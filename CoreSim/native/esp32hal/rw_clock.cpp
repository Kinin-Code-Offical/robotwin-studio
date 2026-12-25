/*
 * [cizim-saati] The C library's clock and calendar on the simulated chip's time. time(), gettimeofday(), localtime() and the
 * rest of a sketch are these (Esp32SketchCompiler renames the computer's own on Windows and wraps them at the link on Linux):
 * the clock counts from nought at a power-on, SNTP or settimeofday() sets it, and it goes on through deep sleep and restarts,
 * which the RTC timer outlives. The time zone is TZ's POSIX rule as newlib reads it: a summer time without its days takes the
 * United States' (second Sunday of March to first Sunday of November). rand() is newlib's generator, with its RAND_MAX.
 */
#include "Arduino.h"
#include "rw_internal.h"
#include "esp_attr.h"
#include <string>
#include <utility>
#include <vector>

namespace {
const uint32_t kSet = 0x5257434Bu;
struct Kept {
    uint32_t mark;
    uint32_t free;
    int64_t base_us;   // the clock less the simulation's time
};
RTC_NOINIT_ATTR Kept g_kept;

int64_t host_us() { return (int64_t)(rw::now_ns() / 1000ull); }

int64_t clock_us() {
    if (!rw::has_api) return 0;
    if (g_kept.mark != kSet) {
        g_kept.mark = kSet;
        g_kept.base_us = -(int64_t)(rw::config.time_origin_ns / 1000ull);
    }
    return host_us() + g_kept.base_us;
}

void read_cost() { rw::charge(rw::cost(1500.0)); }

int64_t floor_div(int64_t a, int64_t b) { return a / b - (a % b != 0 && (a < 0) != (b < 0)); }

/* days since 1 January 1970 of a day of the proleptic Gregorian calendar; m is 1..12 */
int64_t days_of(int64_t y, int m, int d) {
    y -= m <= 2;
    int64_t era = floor_div(y, 400);
    int yoe = (int)(y - era * 400);
    int doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
    return era * 146097 + yoe * 365 + yoe / 4 - yoe / 100 + doy - 719468;
}

bool leap(int64_t y) { return y % 4 == 0 && (y % 100 != 0 || y % 400 == 0); }

void civil(int64_t t, struct tm* out) {
    int64_t days = floor_div(t, 86400);
    int rem = (int)(t - days * 86400);
    out->tm_hour = rem / 3600;
    out->tm_min = rem / 60 % 60;
    out->tm_sec = rem % 60;
    out->tm_wday = (int)(((days + 4) % 7 + 7) % 7);
    int64_t z = days + 719468, era = floor_div(z, 146097);
    int doe = (int)(z - era * 146097);
    int yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    int doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    int mp = (5 * doy + 2) / 153;
    int m = mp + (mp < 10 ? 3 : -9);
    int64_t y = yoe + era * 400 + (m <= 2);
    out->tm_mday = doy - (153 * mp + 2) / 5 + 1;
    out->tm_mon = m - 1;
    out->tm_year = (int)(y - 1900);
    out->tm_yday = (int)(days - days_of(y, 1, 1));
    out->tm_isdst = 0;
}

/* ---- the time zone: TZ=std offset [dst [offset] [,start[/time],end[/time]]] */
struct Rule {
    char kind;       // 'M' month.week.day, 'J' 1..365 without 29 February, 'D' 0..365
    int m, n, d;
    long at;         // s after midnight
    long west;       // the offset in force before the change, s west of Greenwich
    int64_t change;  // UTC, in the year below
};
struct Zone {
    char name[2][11];
    Rule rule[2];    // summer time's start and its end
    bool dst;
    bool north;
    int64_t year;
};
Zone g_zone = {{"GMT", "GMT"}, {}, false, false, -1};
std::vector<std::pair<std::string, std::string>>& env() {
    static std::vector<std::pair<std::string, std::string>> table;
    return table;
}

bool zone_name(const char*& p, char (&name)[11]) {
    const char* from = p;
    bool quoted = *p == '<';
    if (quoted) from = ++p;
    while (quoted ? isalnum((unsigned char)*p) || *p == '+' || *p == '-' : isalpha((unsigned char)*p) != 0) p++;
    size_t n = (size_t)(p - from);
    if (n < 3 || n > 10) return false;
    memcpy(name, from, n);
    name[n] = 0;
    if (!quoted) return true;
    return *p++ == '>';
}

bool number(const char*& p, int* out) {
    if (!isdigit((unsigned char)*p)) return false;
    int v = 0;
    while (isdigit((unsigned char)*p)) v = v * 10 + (*p++ - '0');
    *out = v;
    return true;
}

/* [+-]hh[:mm[:ss]] */
bool span(const char*& p, long* out) {
    const char* q = p;
    int sign = 1, part[3] = {0, 0, 0};
    if (*q == '+' || *q == '-') sign = *q++ == '-' ? -1 : 1;
    if (!number(q, &part[0])) return false;
    for (int i = 1; i < 3 && *q == ':'; i++) {
        q++;
        if (!number(q, &part[i])) return false;
    }
    *out = sign * (part[0] * 3600L + part[1] * 60L + part[2]);
    p = q;
    return true;
}

bool rule_day(const char*& p, Rule& r, bool start) {
    if (*p == ',') p++;
    if (*p == 'M') {
        p++;
        if (!number(p, &r.m) || *p++ != '.' || !number(p, &r.n) || *p++ != '.' || !number(p, &r.d)) return false;
        if (r.m < 1 || r.m > 12 || r.n < 1 || r.n > 5 || r.d > 6) return false;
        r.kind = 'M';
    } else {
        r.kind = *p == 'J' ? 'J' : 'D';
        if (*p == 'J') p++;
        if (!number(p, &r.d)) {
            r.kind = 'M';
            r.m = start ? 3 : 11;
            r.n = start ? 2 : 1;
            r.d = 0;
        }
    }
    r.at = 7200;
    if (*p == '/') {
        p++;
        if (!span(p, &r.at)) return false;
    }
    return true;
}

void set_zone(const char* tz) {
    Zone gmt = {{"GMT", "GMT"}, {}, false, false, -1};
    g_zone = gmt;
    if (!tz || !*tz) return;
    const char* p = *tz == ':' ? tz + 1 : tz;
    Zone z = gmt;
    if (!zone_name(p, z.name[0]) || !span(p, &z.rule[0].west)) return;
    strcpy(z.name[1], z.name[0]);
    z.rule[1].west = z.rule[0].west;
    if (*p) {
        if (!zone_name(p, z.name[1])) return;
        z.dst = true;
        if (!span(p, &z.rule[1].west)) z.rule[1].west = z.rule[0].west - 3600;
        if (!rule_day(p, z.rule[0], true) || !rule_day(p, z.rule[1], false)) return;
    }
    g_zone = z;
}

/* the year's two changes, UTC */
void changes(int64_t year) {
    if (g_zone.year == year) return;
    g_zone.year = year;
    for (Rule& r : g_zone.rule) {
        int64_t day;
        if (r.kind == 'M') {
            int64_t first = days_of(year, r.m, 1), next = r.m == 12 ? days_of(year + 1, 1, 1) : days_of(year, r.m + 1, 1);
            int wday = (int)(((first + 4) % 7 + 7) % 7);
            day = first + (r.d - wday + 7) % 7 + 7 * (r.n - 1);
            while (day >= next) day -= 7;   // the fifth: the last one
        } else if (r.kind == 'J') day = days_of(year, 1, 1) + r.d - 1 + (leap(year) && r.d >= 60 ? 1 : 0);
        else day = days_of(year, 1, 1) + r.d;
        r.change = day * 86400 + r.at + r.west;
    }
    g_zone.north = g_zone.rule[0].change < g_zone.rule[1].change;
}

void local(int64_t t, struct tm* out) {
    int dst = 0;
    if (g_zone.dst) {
        civil(t, out);
        changes(out->tm_year + 1900ll);
        bool after = t >= g_zone.rule[0].change, before = t < g_zone.rule[1].change;
        dst = (g_zone.north ? after && before : after || before) ? 1 : 0;
    }
    civil(t - g_zone.rule[dst].west, out);
    out->tm_isdst = dst;
}

/* the fields as they stand, on UTC, out of range ones carried over */
int64_t seconds_of(const struct tm* tm) {
    int64_t months = (tm->tm_year + 1900ll) * 12 + tm->tm_mon;
    int64_t year = floor_div(months, 12);
    return (days_of(year, (int)(months - year * 12) + 1, 1) + tm->tm_mday - 1) * 86400ll + tm->tm_hour * 3600ll + tm->tm_min * 60ll + tm->tm_sec;
}

int64_t made(struct tm* tm) {
    int64_t t = seconds_of(tm);
    int dst = 0;
    if (g_zone.dst) {
        const Rule* r = g_zone.rule;
        struct tm c;
        civil(t, &c);
        changes(c.tm_year + 1900ll);
        dst = tm->tm_isdst > 0 ? 1 : tm->tm_isdst;
        int64_t start = r[0].change - r[1].west, end_dst = r[1].change - r[1].west, end_std = r[1].change - r[0].west;
        if (t < end_std || t >= end_dst) {   // outside the hour that comes twice, which the caller decides
            int real = (g_zone.north ? t >= start && t < end_std : t >= start || t < end_std) ? 1 : 0;
            if (dst >= 0 && dst != real) {
                long by = r[0].west - r[1].west;
                t += real ? by : -by;
            }
            dst = real;
        }
    }
    civil(t, tm);
    tm->tm_isdst = dst;
    return t + g_zone.rule[dst == 1 ? 1 : 0].west;
}

/* ---- text */
const char* const kDays[] = {"Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"};
const char* const kMonths[] = {"January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"};
const char* name_of(const char* const* names, int count, int at) { return at >= 0 && at < count ? names[at] : "?"; }

/* ISO 8601's week and the year it belongs to */
int iso_week(const struct tm* tm, int64_t* year) {
    int wday = (tm->tm_wday + 6) % 7;                 // Monday 0
    int week = (tm->tm_yday - wday + 10) / 7;
    int64_t y = tm->tm_year + 1900ll;
    auto weeks = [](int64_t of) {
        int jan1 = (int)(((days_of(of, 1, 1) + 3) % 7 + 7) % 7);
        return jan1 == 3 || (jan1 == 2 && leap(of)) ? 53 : 52;
    };
    if (week < 1) week = weeks(--y);
    else if (week > weeks(y)) {
        week = 1;
        y++;
    }
    *year = y;
    return week;
}

void put(std::string& out, const char* format, ...) {
    char s[48];
    va_list ap;
    va_start(ap, format);
    vsnprintf(s, sizeof s, format, ap);
    va_end(ap);
    out += s;
}

void format_time(std::string& out, const char* f, const struct tm* tm) {
    for (; *f; f++) {
        if (*f != '%') {
            out += *f;
            continue;
        }
        f++;
        if (*f == 'E' || *f == 'O') f++;
        int h12 = tm->tm_hour % 12 ? tm->tm_hour % 12 : 12;
        int64_t year = tm->tm_year + 1900ll, iso = 0;
        switch (*f) {
        case 0: return;
        case 'a': out.append(name_of(kDays, 7, tm->tm_wday), 0, 3); break;
        case 'A': out += name_of(kDays, 7, tm->tm_wday); break;
        case 'b': case 'h': out.append(name_of(kMonths, 12, tm->tm_mon), 0, 3); break;
        case 'B': out += name_of(kMonths, 12, tm->tm_mon); break;
        case 'c': format_time(out, "%a %b %e %H:%M:%S %Y", tm); break;
        case 'C': put(out, "%02d", (int)floor_div(year, 100)); break;
        case 'd': put(out, "%02d", tm->tm_mday); break;
        case 'D': case 'x': format_time(out, "%m/%d/%y", tm); break;
        case 'e': put(out, "%2d", tm->tm_mday); break;
        case 'F': format_time(out, "%Y-%m-%d", tm); break;
        case 'g': iso_week(tm, &iso); put(out, "%02d", (int)(iso - floor_div(iso, 100) * 100)); break;
        case 'G': iso_week(tm, &iso); put(out, "%lld", (long long)iso); break;
        case 'H': put(out, "%02d", tm->tm_hour); break;
        case 'I': put(out, "%02d", h12); break;
        case 'j': put(out, "%03d", tm->tm_yday + 1); break;
        case 'k': put(out, "%2d", tm->tm_hour); break;
        case 'l': put(out, "%2d", h12); break;
        case 'm': put(out, "%02d", tm->tm_mon + 1); break;
        case 'M': put(out, "%02d", tm->tm_min); break;
        case 'n': out += '\n'; break;
        case 'p': out += tm->tm_hour < 12 ? "AM" : "PM"; break;
        case 'P': out += tm->tm_hour < 12 ? "am" : "pm"; break;
        case 'r': format_time(out, "%I:%M:%S %p", tm); break;
        case 'R': format_time(out, "%H:%M", tm); break;
        case 's': {
            struct tm copy = *tm;
            put(out, "%lld", (long long)made(&copy));
            break;
        }
        case 'S': put(out, "%02d", tm->tm_sec); break;
        case 't': out += '\t'; break;
        case 'T': case 'X': format_time(out, "%H:%M:%S", tm); break;
        case 'u': put(out, "%d", tm->tm_wday ? tm->tm_wday : 7); break;
        case 'U': put(out, "%02d", (tm->tm_yday + 7 - tm->tm_wday) / 7); break;
        case 'V': put(out, "%02d", iso_week(tm, &iso)); break;
        case 'w': put(out, "%d", tm->tm_wday); break;
        case 'W': put(out, "%02d", (tm->tm_yday + 7 - (tm->tm_wday + 6) % 7) / 7); break;
        case 'y': put(out, "%02d", (int)(year - floor_div(year, 100) * 100)); break;
        case 'Y': put(out, "%lld", (long long)year); break;
        case 'z':
            if (tm->tm_isdst >= 0) {
                long west = g_zone.rule[tm->tm_isdst > 0 ? 1 : 0].west;
                put(out, "%c%02ld%02ld", west > 0 ? '-' : '+', labs(west) / 3600, labs(west) / 60 % 60);
            }
            break;
        case 'Z':
            if (tm->tm_isdst >= 0) out += g_zone.name[tm->tm_isdst > 0 ? 1 : 0];
            break;
        case '%': out += '%'; break;
        default: break;
        }
    }
}

size_t text_of(char* s, size_t max, const char* format, const struct tm* tm) {
    std::string out;
    format_time(out, format, tm);
    if (out.size() + 1 > max) return 0;
    memcpy(s, out.c_str(), out.size() + 1);
    return out.size();
}

char* line_of(const struct tm* tm, char* buf) {
    sprintf(buf, "%.3s %.3s%3d %.2d:%.2d:%.2d %d\n", name_of(kDays, 7, tm->tm_wday), name_of(kMonths, 12, tm->tm_mon), tm->tm_mday,
            tm->tm_hour, tm->tm_min, tm->tm_sec, tm->tm_year + 1900);
    return buf;
}

struct tm g_tm;       // localtime()'s and gmtime()'s own
char g_line[40];      // asctime()'s and ctime()'s

template <class T> T* told(T* t, int64_t v) {
    if (t) *t = (T)v;
    return t;
}

/* ---- newlib's rand() */
uint64_t g_next = 1;

int next_random(uint64_t* next) {
    *next = *next * 6364136223846793005ull + 1;
    return (int)((*next >> 32) & 0x7fffffffu);
}

int set_env(const char* name, const char* value, int overwrite) {
    if (!name || !*name || strchr(name, '=') || !value) return -1;
    for (auto& e : env()) {
        if (e.first != name) continue;
        if (!overwrite) return 0;
        e.second = value;
        if (e.first == "TZ") set_zone(value);
        return 0;
    }
    env().push_back({name, value});
    if (strcmp(name, "TZ") == 0) set_zone(value);
    return 0;
}

int unset_env(const char* name) {
    if (!name || !*name) return -1;
    for (size_t i = 0; i < env().size(); i++)
        if (env()[i].first == name) env().erase(env().begin() + i--);
    if (strcmp(name, "TZ") == 0) set_zone(nullptr);
    return 0;
}

char* get_env(const char* name) {
    for (auto& e : env())
        if (name && e.first == name) return &e.second[0];
    return nullptr;
}

void read_clock(int64_t* s, int64_t* us) {
    read_cost();
    int64_t t = clock_us();
    *s = floor_div(t, 1000000);
    *us = t - *s * 1000000;
}
}  // namespace

namespace rw {
time_t wall_clock() { return (time_t)floor_div(clock_us(), 1000000); }

void set_wall_clock(int64_t utc_us) {
    clock_us();
    g_kept.base_us = utc_us - host_us();
}
}  // namespace rw

/* ======================================================================= the C library's names */
extern "C" {
int rand(void);
void srand(unsigned int seed);

#ifdef _WIN32
/* renamed for the whole build (Esp32SketchCompiler.ClockNames): rw_time64 and so on, what <time.h>'s time() and the rest call */
__time64_t __cdecl _time64(__time64_t* t) {
    int64_t s, us;
    read_clock(&s, &us);
    if (t) *t = s;
    return s;
}
struct tm* __cdecl _localtime64(__time64_t const* t) { return t ? (local(*t, &g_tm), &g_tm) : nullptr; }
struct tm* __cdecl _gmtime64(__time64_t const* t) { return t ? (civil(*t, &g_tm), &g_tm) : nullptr; }
errno_t __cdecl _localtime64_s(struct tm* out, __time64_t const* t) { return out && t ? (local(*t, out), 0) : EINVAL; }
errno_t __cdecl _gmtime64_s(struct tm* out, __time64_t const* t) { return out && t ? (civil(*t, out), 0) : EINVAL; }
__time64_t __cdecl _mktime64(struct tm* tm) { return tm ? made(tm) : -1; }
__time64_t __cdecl _mkgmtime64(struct tm* tm) {
    if (!tm) return -1;
    int64_t t = seconds_of(tm);
    civil(t, tm);
    return t;
}
char* __cdecl _ctime64(__time64_t const* t) { return t ? line_of(_localtime64(t), g_line) : nullptr; }
char* __cdecl asctime(struct tm const* tm) { return tm ? line_of(tm, g_line) : nullptr; }
size_t __cdecl strftime(char* s, size_t max, char const* format, struct tm const* tm) { return s && format && tm ? text_of(s, max, format, tm) : 0; }
char* __cdecl getenv(char const* name) { return get_env(name); }
int __cdecl rand(void) { return next_random(&g_next); }
void __cdecl srand(unsigned int seed) { g_next = seed; }

struct tm* localtime_r(const time_t* t, struct tm* out) { return t && out ? (local(*t, out), out) : nullptr; }
struct tm* gmtime_r(const time_t* t, struct tm* out) { return t && out ? (civil(*t, out), out) : nullptr; }
char* asctime_r(const struct tm* tm, char* buf) { return tm && buf ? line_of(tm, buf) : nullptr; }
char* ctime_r(const time_t* t, char* buf) {
    struct tm l;
    return t && buf ? line_of(localtime_r(t, &l), buf) : nullptr;
}
int setenv(const char* name, const char* value, int overwrite) { return set_env(name, value, overwrite); }
int unsetenv(const char* name) { return unset_env(name); }
int gettimeofday(struct timeval* tv, void*) {
    int64_t s, us;
    read_clock(&s, &us);
    if (tv) {
        tv->tv_sec = (time_t)s;
        tv->tv_usec = (long)us;
    }
    return 0;
}
int settimeofday(const struct timeval* tv, const struct timezone*) {
    read_cost();
    if (tv) rw::set_wall_clock((int64_t)tv->tv_sec * 1000000 + tv->tv_usec);
    return 0;
}
int clock_gettime(clockid_t id, struct timespec* tp) {
    if (!tp || (id != CLOCK_REALTIME && id != CLOCK_MONOTONIC)) return -1;
    int64_t s, us;
    read_clock(&s, &us);
    if (id == CLOCK_MONOTONIC) {
        int64_t up = (int64_t)(rw::uptime_ns() / 1000ull);
        s = up / 1000000;
        us = up % 1000000;
    }
    tp->tv_sec = (time_t)s;
    tp->tv_nsec = (long)us * 1000;
    return 0;
}
int clock_settime(clockid_t id, const struct timespec* tp) {
    if (!tp || id != CLOCK_REALTIME) return -1;
    rw::set_wall_clock((int64_t)tp->tv_sec * 1000000 + tp->tv_nsec / 1000);
    return 0;
}
#else
/* the linker gives these to every call of the names they wrap (Esp32SketchCompiler.GccLink); with 64-bit time_t glibc's headers
   call the second name of each pair */
#define RW_WRAP2(ret, name, name64, args, ...) \
    ret __wrap_##name args __VA_ARGS__ \
    ret __wrap_##name64 args __VA_ARGS__

RW_WRAP2(time_t, time, __time64, (time_t* t), {
    int64_t s, us;
    read_clock(&s, &us);
    if (t) *t = (time_t)s;
    return (time_t)s;
})
RW_WRAP2(struct tm*, localtime, __localtime64, (const time_t* t), { return t ? (local(*t, &g_tm), &g_tm) : nullptr; })
RW_WRAP2(struct tm*, gmtime, __gmtime64, (const time_t* t), { return t ? (civil(*t, &g_tm), &g_tm) : nullptr; })
RW_WRAP2(struct tm*, localtime_r, __localtime64_r, (const time_t* t, struct tm* out), { return t && out ? (local(*t, out), out) : nullptr; })
RW_WRAP2(struct tm*, gmtime_r, __gmtime64_r, (const time_t* t, struct tm* out), { return t && out ? (civil(*t, out), out) : nullptr; })
RW_WRAP2(time_t, mktime, __mktime64, (struct tm* tm), { return tm ? (time_t)made(tm) : (time_t)-1; })
RW_WRAP2(time_t, timegm, __timegm64, (struct tm* tm), {
    if (!tm) return (time_t)-1;
    int64_t t = seconds_of(tm);
    civil(t, tm);
    return (time_t)t;
})
RW_WRAP2(char*, ctime, __ctime64, (const time_t* t), {
    if (!t) return nullptr;
    local(*t, &g_tm);
    return line_of(&g_tm, g_line);
})
RW_WRAP2(char*, ctime_r, __ctime64_r, (const time_t* t, char* buf), {
    if (!t || !buf) return nullptr;
    struct tm l;
    local(*t, &l);
    return line_of(&l, buf);
})
RW_WRAP2(int, gettimeofday, __gettimeofday64, (struct timeval* tv, void*), {
    int64_t s, us;
    read_clock(&s, &us);
    if (tv) {
        tv->tv_sec = (time_t)s;
        tv->tv_usec = (suseconds_t)us;
    }
    return 0;
})
RW_WRAP2(int, settimeofday, __settimeofday64, (const struct timeval* tv, const struct timezone*), {
    read_cost();
    if (tv) rw::set_wall_clock((int64_t)tv->tv_sec * 1000000 + tv->tv_usec);
    return 0;
})
char* __wrap_asctime(const struct tm* tm) { return tm ? line_of(tm, g_line) : nullptr; }
char* __wrap_asctime_r(const struct tm* tm, char* buf) { return tm && buf ? line_of(tm, buf) : nullptr; }
size_t __wrap_strftime(char* s, size_t max, const char* format, const struct tm* tm) { return s && format && tm ? text_of(s, max, format, tm) : 0; }
char* __wrap_getenv(const char* name) { return get_env(name); }
int __wrap_setenv(const char* name, const char* value, int overwrite) { return set_env(name, value, overwrite); }
int __wrap_unsetenv(const char* name) { return unset_env(name); }
void __wrap_tzset(void) {}
int __wrap_rand(void) { return next_random(&g_next); }
void __wrap_srand(unsigned int seed) { g_next = seed; }
#endif
}

#ifdef _WIN32
/* ---- strptime(): the fields the text gives, the others left as they were */
namespace {
bool digits(const char*& s, int most, int* out) {
    while (isspace((unsigned char)*s)) s++;
    if (!isdigit((unsigned char)*s)) return false;
    int v = 0;
    for (int i = 0; i < most && isdigit((unsigned char)*s); i++) v = v * 10 + (*s++ - '0');
    *out = v;
    return true;
}

bool word(const char*& s, const char* const* names, int count, int* out) {
    for (int i = 0; i < count; i++) {
        size_t whole = strlen(names[i]);
        for (size_t n : {whole, (size_t)3})
            if (_strnicmp(s, names[i], n) == 0) {
                s += n;
                *out = i;
                return true;
            }
    }
    return false;
}

const char* parse(const char* s, const char* f, struct tm* tm, int* half) {
    for (; s && *f; f++) {
        if (isspace((unsigned char)*f)) {
            while (isspace((unsigned char)*s)) s++;
            continue;
        }
        if (*f != '%') {
            if (*s++ != *f) return nullptr;
            continue;
        }
        f++;
        if (*f == 'E' || *f == 'O') f++;
        int v = 0;
        bool ok = true;
        switch (*f) {
        case 'a': case 'A': ok = word(s, kDays, 7, &tm->tm_wday); break;
        case 'b': case 'B': case 'h': ok = word(s, kMonths, 12, &tm->tm_mon); break;
        case 'c': s = parse(s, "%a %b %e %H:%M:%S %Y", tm, half); break;
        case 'd': case 'e': ok = digits(s, 2, &tm->tm_mday); break;
        case 'D': case 'x': s = parse(s, "%m/%d/%y", tm, half); break;
        case 'F': s = parse(s, "%Y-%m-%d", tm, half); break;
        case 'H': case 'k': ok = digits(s, 2, &tm->tm_hour); break;
        case 'I': case 'l':
            ok = digits(s, 2, &v);
            tm->tm_hour = v % 12 + (*half == 1 ? 12 : 0);
            break;
        case 'j': if ((ok = digits(s, 3, &v))) tm->tm_yday = v - 1; break;
        case 'm': if ((ok = digits(s, 2, &v))) tm->tm_mon = v - 1; break;
        case 'M': ok = digits(s, 2, &tm->tm_min); break;
        case 'n': case 't': while (isspace((unsigned char)*s)) s++; break;
        case 'p': {
            static const char* const kHalves[] = {"AM", "PM"};
            ok = false;
            for (int i = 0; i < 2 && !ok; i++)
                if (_strnicmp(s, kHalves[i], 2) == 0) {
                    ok = true;
                    s += 2;
                    *half = i;
                    tm->tm_hour = tm->tm_hour % 12 + 12 * i;
                }
            break;
        }
        case 'r': s = parse(s, "%I:%M:%S %p", tm, half); break;
        case 'R': s = parse(s, "%H:%M", tm, half); break;
        case 'S': ok = digits(s, 2, &tm->tm_sec); break;
        case 'T': case 'X': s = parse(s, "%H:%M:%S", tm, half); break;
        case 'w': ok = digits(s, 1, &tm->tm_wday); break;
        case 'y': if ((ok = digits(s, 2, &v))) tm->tm_year = v < 69 ? v + 100 : v; break;
        case 'Y': if ((ok = digits(s, 4, &v))) tm->tm_year = v - 1900; break;
        case '%': ok = *s++ == '%'; break;
        default: ok = false; break;
        }
        if (!ok) return nullptr;
    }
    return s;
}
}  // namespace

extern "C" char* strptime(const char* text, const char* format, struct tm* tm) {
    int half = -1;
    if (!text || !format || !tm) return nullptr;
    const char* end = parse(text, format, tm, &half);
    if (end && tm->tm_mday > 0) {   // the weekday and the day of the year follow from the date
        struct tm c;
        struct tm d = *tm;
        d.tm_hour = d.tm_min = d.tm_sec = 0;
        civil(seconds_of(&d), &c);
        tm->tm_wday = c.tm_wday;
        tm->tm_yday = c.tm_yday;
    }
    return const_cast<char*>(end);
}
#endif
