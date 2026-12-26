/*
 * [isolation] The ESP32 fast mode's sketch host: runs one compiled sketch DLL in a process of its own, so a sketch that
 * crashes, hangs or misbehaves cannot take the app down with it and, started by the app in an AppContainer inside a job,
 * cannot reach the user's files, the network, other processes or the desktop.
 *
 * Everything the sketch does goes through rw_host_api; this program hands it to the app over one shared section
 * (Esp32SketchProcess.cs mirrors the layout below):
 *   - writes (pin modes and levels, PWM, DAC, UART, logs, system events, the end of an I2C transfer) are queued with the
 *     sketch's time and the app takes them, in order, at the next exchange;
 *   - pin reads (levels, voltages, touch) come from the snapshot the app writes before each command: the circuit does
 *     not move while the sketch runs its slice, so they are exactly what the app would answer; only a pin a module's
 *     interrupt output is wired to (OffHeard) first gives the app what is queued, since the sketch's own transaction with
 *     the module moves it;
 *   - I2C bytes and radio / SPI / LED strip requests wait for the app's answer.
 * The app sends one command at a time (init, start, run until, stop, pin change, serial input …) and answers the
 * host's requests until the command is done.
 *
 * Windows: rw_sketch_host.exe <sketch.dll> <section handle> <app event handle> <host event handle>
 * (handles inherited from the app, as decimal numbers).
 * [esp32-linux] Linux: linked with one sketch into a program of its own, started with the shared file's path; the events are
 * two words at the section's start, waited on with futex, and the program puts itself in the sandbox (seccomp).
 */
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#else
#include <errno.h>
#include <fcntl.h>
#include <linux/audit.h>
#include <linux/filter.h>
#include <linux/futex.h>
#include <linux/seccomp.h>
#include <pthread.h>
#include <sched.h>
#include <sys/mman.h>
#include <sys/prctl.h>
#include <sys/resource.h>
#include <sys/syscall.h>
#include <time.h>
#include <unistd.h>
#endif
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include "rw_host_api.h"

namespace {

const uint32_t Magic = 0x31585752;   // "RWX1"
const uint32_t LayoutVersion = 2;   // 2: 64 pins (a Nucleo-64's 52 digital pins)
const int Gpios = 64;

// Offsets in the shared section: keep in sync with Esp32SketchProcess.cs.
const size_t OffAppEvent = 8;        // u32      [esp32-linux] 1: a packet is waiting in OffUp
const size_t OffHostEvent = 12;      // u32      [esp32-linux] 1: a packet is waiting in OffDown
const size_t OffDown = 64;           // Packet: app -> host
const size_t OffUp = 128;            // Packet: host -> app
const size_t OffLevel = 192;         // u8[64]   digitalRead
const size_t OffTouch = 256;         // i32[64]  touchRead
const size_t OffVolts = 512;         // f64[64]  analogRead
const size_t OffQueueUsed = 1024;    // u32      bytes queued
const size_t OffHeard = 1088;        // u8[64]   1: what the sketch does on a bus moves this pin's level
const size_t OffDownData = 2048;
const size_t DataSize = 65536;
const size_t OffUpData = OffDownData + DataSize;
const size_t OffQueue = OffUpData + DataSize;
const size_t QueueSize = 262144;
const size_t SectionSize = OffQueue + QueueSize;

#pragma pack(push, 8)
struct Packet
{
    int32_t op, i0, i1, i2;
    int64_t l0, l1;
    uint64_t u0;   // the sketch's time (ns) when the host sends it; the command's time argument when the app does
    double d0, d1;
    int32_t len, cap;
};

struct Record
{
    int32_t op, i0, i1, len;
    int64_t l0;
    uint64_t t;
    double d0, d1;
};
#pragma pack(pop)
static_assert(sizeof(Packet) == 64, "Packet layout");
static_assert(sizeof(Record) == 48, "Record layout");

enum Command { CmdInit = 1, CmdStart, CmdRunUntil, CmdStop, CmdPinChanged, CmdSerialRx, CmdNow, CmdStatus, CmdMemory, CmdExit, CmdBreak };
enum UpKind { UpDone = 100, UpDrain, UpI2cStart, UpI2cWrite, UpI2cRead, UpRadio, UpReady };
enum RecordKind { RecLog = 1, RecPinMode, RecDigitalWrite, RecPwm, RecDac, RecSerialBegin, RecSerialWrite, RecSystemEvent, RecI2cStop };

uint8_t* g_mem;

typedef int (*AbiFn)(void);
typedef int (*InitFn)(const rw_host_api*, const rw_config*);
typedef int (*StartFn)(uint64_t);
typedef int (*RunUntilFn)(uint64_t);
typedef void (*StopFn)(void);
typedef void (*PinChangedFn)(int, int, uint64_t);
typedef int (*SerialRxFn)(int, const uint8_t*, int);
typedef uint64_t (*NowFn)(void);
typedef int (*StatusFn)(char*, int);
typedef void (*MemoryFn)(uint64_t*, uint64_t*);
typedef void (*SetBreaksFn)(const int*, int);
typedef void (*VoidFn)(void);
typedef int (*IntFn)(void);
typedef int (*OneThreadFn)(int);
typedef uint64_t (*NextDueFn)(void);
typedef void (*SkippedFn)(uint64_t, uint64_t);

AbiFn g_abi;
InitFn g_init;
StartFn g_start;
RunUntilFn g_run_until;
StopFn g_stop;
PinChangedFn g_pin_changed;
SerialRxFn g_serial_rx;
NowFn g_now;
StatusFn g_status;
MemoryFn g_memory;
SetBreaksFn g_set_breaks;   // [d8-7] breakpoints, absent in builds before them
VoidFn g_break_next;
IntFn g_break_where;
VoidFn g_resume;
NextDueFn g_next_due;   // [bos-dilim] absent in builds before it
SkippedFn g_skipped;

Packet* Down() { return reinterpret_cast<Packet*>(g_mem + OffDown); }
Packet* Up() { return reinterpret_cast<Packet*>(g_mem + OffUp); }
uint32_t& QueueUsed() { return *reinterpret_cast<uint32_t*>(g_mem + OffQueueUsed); }
uint64_t Now() { return g_now ? g_now() : 0; }

#ifdef _WIN32
HANDLE g_app;    // set by the host: a packet is waiting in OffUp
HANDLE g_host;   // set by the app: a packet is waiting in OffDown
CRITICAL_SECTION g_cs;

void Enter() { EnterCriticalSection(&g_cs); }
void Leave() { LeaveCriticalSection(&g_cs); }
void Fence() { MemoryBarrier(); }
void SignalApp() { SetEvent(g_app); }
[[noreturn]] void Quit(int code) { ExitProcess(static_cast<UINT>(code)); }

// [perf] The app's next command (or its answer) usually comes within microseconds: poll the event for up to 50 us before
// sleeping on it, since a sleep and a wake-up cost a thread switch each, thousands of times a simulated second.
bool WaitHost()
{
    static LONGLONG spin = 0;
    if (spin == 0)
    {
        LARGE_INTEGER f;
        QueryPerformanceFrequency(&f);
        SYSTEM_INFO si;
        GetSystemInfo(&si);
        spin = si.dwNumberOfProcessors > 1 ? f.QuadPart / 20000 : -1;
    }

    if (spin > 0)
    {
        LARGE_INTEGER t0, t;
        QueryPerformanceCounter(&t0);
        for (;;)
        {
            DWORD r = WaitForSingleObject(g_host, 0);
            if (r == WAIT_OBJECT_0) return true;
            if (r != WAIT_TIMEOUT) return false;
            QueryPerformanceCounter(&t);
            if (t.QuadPart - t0.QuadPart > spin) break;
            YieldProcessor();
        }
    }

    return WaitForSingleObject(g_host, INFINITE) == WAIT_OBJECT_0;
}

#else
pthread_mutex_t g_cs = PTHREAD_MUTEX_INITIALIZER;
pid_t g_parent;
bool g_spin;

void Enter() { pthread_mutex_lock(&g_cs); }
void Leave() { pthread_mutex_unlock(&g_cs); }
void Fence() { __atomic_thread_fence(__ATOMIC_SEQ_CST); }
[[noreturn]] void Quit(int code) { _exit(code); }

uint32_t* Word(size_t at) { return reinterpret_cast<uint32_t*>(g_mem + at); }

void SignalApp()
{
    __atomic_store_n(Word(OffAppEvent), 1u, __ATOMIC_SEQ_CST);
    syscall(SYS_futex, Word(OffAppEvent), FUTEX_WAKE, 1, nullptr, nullptr, 0);
}

bool TakeHostEvent()
{
    uint32_t one = 1;
    return __atomic_compare_exchange_n(Word(OffHostEvent), &one, 0u, false, __ATOMIC_SEQ_CST, __ATOMIC_SEQ_CST);
}

uint64_t ClockNs()
{
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return static_cast<uint64_t>(t.tv_sec) * 1000000000ull + static_cast<uint64_t>(t.tv_nsec);
}

// As on Windows: polls for up to 50 us, then sleeps. Once a second it looks whether the app is still there.
bool WaitHost()
{
    if (g_spin)
    {
        uint64_t until = ClockNs() + 50000;
        do
        {
            for (int i = 0; i < 32; i++)
            {
                if (TakeHostEvent()) return true;
                __builtin_ia32_pause();
            }
        }
        while (ClockNs() < until);
    }

    for (;;)
    {
        if (TakeHostEvent()) return true;
        struct { long sec, nsec; } second = { 1, 0 };   // the kernel's 32-bit timespec, whatever time_t is here
        syscall(SYS_futex, Word(OffHostEvent), FUTEX_WAIT, 0, &second, nullptr, 0);
        if (getppid() != g_parent) return false;
    }
}

#endif

void Post(Packet p)
{
    p.u0 = Now();
    *Up() = p;
    Fence();
    SignalApp();
}

// One request to the app: it first takes the queue, then answers this packet.
void Exchange(Packet& p)
{
    Post(p);
    if (!WaitHost()) Quit(3);
    Fence();
    p = *Down();
}

void Queue(int32_t op, int32_t i0, int32_t i1, int64_t l0, double d0, double d1, const void* data, int len)
{
    if (len < 0 || !data) len = 0;
    size_t need = sizeof(Record) + ((static_cast<size_t>(len) + 7) & ~static_cast<size_t>(7));
    Enter();
    if (QueueUsed() + need > QueueSize)
    {
        Packet p = {};
        p.op = UpDrain;
        Exchange(p);
    }

    Record* r = reinterpret_cast<Record*>(g_mem + OffQueue + QueueUsed());
    r->op = op;
    r->i0 = i0;
    r->i1 = i1;
    r->len = len;
    r->l0 = l0;
    r->t = Now();
    r->d0 = d0;
    r->d1 = d1;
    if (len > 0) memcpy(r + 1, data, static_cast<size_t>(len));
    QueueUsed() += static_cast<uint32_t>(need);
    Leave();
}

int Request(Packet& p)
{
    Enter();
    Exchange(p);
    Leave();
    return static_cast<int>(p.l0);
}

// ---------------------------------------------------------------- rw_host_api for the sketch

void CbLog(void*, int level, const char* message)
{
    int n = message ? static_cast<int>(strnlen(message, 16000)) : 0;
    char empty = 0;
    Queue(RecLog, level, 0, 0, 0, 0, message ? message : &empty, n + 1);   // with its terminating zero
}

void CbPinMode(void*, int gpio, int mode) { Queue(RecPinMode, gpio, mode, 0, 0, 0, nullptr, 0); }
void CbDigitalWrite(void*, int gpio, int level) { Queue(RecDigitalWrite, gpio, level, 0, 0, 0, nullptr, 0); }
int CbDigitalRead(void*, int gpio)
{
    if (gpio < 0 || gpio >= Gpios) return 0;
    if (g_mem[OffHeard + gpio])
    {
        Enter();
        if (QueueUsed() > 0)
        {
            Packet p = {};
            p.op = UpDrain;
            Exchange(p);
        }

        Leave();
    }

    return g_mem[OffLevel + gpio];
}

double CbAnalogRead(void*, int gpio) { return gpio >= 0 && gpio < Gpios ? reinterpret_cast<const double*>(g_mem + OffVolts)[gpio] : 0.0; }
void CbPwmWrite(void*, int gpio, double frequency, double duty) { Queue(RecPwm, gpio, 0, 0, frequency, duty, nullptr, 0); }
void CbDacWrite(void*, int gpio, double volts) { Queue(RecDac, gpio, 0, 0, volts, 0, nullptr, 0); }
int CbTouchRead(void*, int gpio) { return gpio >= 0 && gpio < Gpios ? reinterpret_cast<const int32_t*>(g_mem + OffTouch)[gpio] : 0; }
void CbSerialBegin(void*, int port, uint32_t baud) { Queue(RecSerialBegin, port, 0, static_cast<int64_t>(baud), 0, 0, nullptr, 0); }

void CbSerialWrite(void*, int port, const uint8_t* data, int length)
{
    while (data && length > 0)
    {
        int n = length < 16384 ? length : 16384;
        Queue(RecSerialWrite, port, 0, 0, 0, 0, data, n);
        data += n;
        length -= n;
    }
}

int CbI2cStart(void*, int bus, int address, int read)
{
    Packet p = {};
    p.op = UpI2cStart;
    p.i0 = bus;
    p.i1 = address;
    p.i2 = read;
    return Request(p);
}

int CbI2cWrite(void*, int bus, int value)
{
    Packet p = {};
    p.op = UpI2cWrite;
    p.i0 = bus;
    p.i1 = value;
    return Request(p);
}

int CbI2cRead(void*, int bus, int ack)
{
    Packet p = {};
    p.op = UpI2cRead;
    p.i0 = bus;
    p.i1 = ack;
    return Request(p);
}

void CbI2cStop(void*, int bus) { Queue(RecI2cStop, bus, 0, 0, 0, 0, nullptr, 0); }
void CbSystemEvent(void*, int kind, int64_t arg) { Queue(RecSystemEvent, kind, 0, arg, 0, 0, nullptr, 0); }

int CbRadioRequest(void*, int op, const void* in, int inLength, void* out, int outCapacity)
{
    if (inLength < 0 || !in) inLength = 0;
    if (outCapacity < 0 || !out) outCapacity = 0;
    if (inLength > static_cast<int>(DataSize)) inLength = static_cast<int>(DataSize);
    if (outCapacity > static_cast<int>(DataSize)) outCapacity = static_cast<int>(DataSize);
    Enter();
    if (inLength > 0) memcpy(g_mem + OffUpData, in, static_cast<size_t>(inLength));
    // The answer is written over what the caller's buffer held, as it is in the app's own process.
    if (outCapacity > 0) memcpy(g_mem + OffDownData, out, static_cast<size_t>(outCapacity));
    Packet p = {};
    p.op = UpRadio;
    p.i0 = op;
    p.len = inLength;
    p.cap = outCapacity;
    Exchange(p);
    if (outCapacity > 0) memcpy(out, g_mem + OffDownData, static_cast<size_t>(outCapacity));
    Leave();
    return static_cast<int>(p.l0);
}

rw_host_api g_api;

#ifdef _WIN32
template <typename T>
bool Bind(HMODULE dll, const char* name, T& fn)
{
    fn = reinterpret_cast<T>(GetProcAddress(dll, name));
    return fn != nullptr;
}

HANDLE HandleArg(const wchar_t* s) { return reinterpret_cast<HANDLE>(static_cast<uintptr_t>(_wcstoui64(s, nullptr, 10))); }

// Maps the section and loads the sketch; 0, or the exit code.
int Open(int argc, wchar_t** argv, Packet& ready)
{
    if (argc < 5) return 2;
    // A crash is the app's to report (the sketch's own handler writes the Guru Meditation text): no Windows dialog.
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    HANDLE section = HandleArg(argv[2]);
    g_app = HandleArg(argv[3]);
    g_host = HandleArg(argv[4]);
    g_mem = static_cast<uint8_t*>(MapViewOfFile(section, FILE_MAP_ALL_ACCESS, 0, 0, SectionSize));
    if (!g_mem || *reinterpret_cast<uint32_t*>(g_mem) != Magic || reinterpret_cast<uint32_t*>(g_mem)[1] != LayoutVersion) return 3;
    InitializeCriticalSection(&g_cs);

    HMODULE dll = LoadLibraryW(argv[1]);
    if (!dll)
    {
        ready.l0 = -1;
        ready.l1 = static_cast<int64_t>(GetLastError());
        Post(ready);
        return 4;
    }

    bool ok = Bind(dll, "rw_abi_version", g_abi) && Bind(dll, "rw_init", g_init) && Bind(dll, "rw_start", g_start) &&
              Bind(dll, "rw_run_until", g_run_until) && Bind(dll, "rw_stop", g_stop) && Bind(dll, "rw_pin_changed", g_pin_changed) &&
              Bind(dll, "rw_serial_rx", g_serial_rx) && Bind(dll, "rw_now_ns", g_now) && Bind(dll, "rw_status_message", g_status);
    Bind(dll, "rw_memory", g_memory);   // absent in builds before it
    Bind(dll, "rw_set_breakpoints", g_set_breaks);
    Bind(dll, "rw_break_next", g_break_next);
    Bind(dll, "rw_break_where", g_break_where);
    Bind(dll, "rw_resume", g_resume);
    Bind(dll, "rw_next_due", g_next_due);
    Bind(dll, "rw_skipped", g_skipped);
    // [cizim-lif] this process is the sketch's own: its tasks are fibers of this thread, unless it has variables per thread
    OneThreadFn one_thread, per_thread;
    if (Bind(dll, "rw_one_thread", one_thread) && !Bind(dll, "rw_per_thread", per_thread)) one_thread(1);
    if (!ok)
    {
        ready.l0 = -2;
        Post(ready);
        return 5;
    }

    return 0;
}
#else
// The sketch may only compute, start threads, read the clock and use its own memory and the shared section: no files, no
// network, no processes. Anything else answers EPERM (clone3 ENOSYS: the C library then uses clone).
bool Sandbox()
{
#if defined(__i386__)
    static const int allowed[] = {
        SYS_futex, SYS_clock_gettime, SYS_gettimeofday, SYS_time, SYS_mmap2, SYS_munmap, SYS_mprotect, SYS_mremap, SYS_madvise,
        SYS_brk, SYS_clone, SYS_set_robust_list, SYS_set_thread_area, SYS_get_thread_area, SYS_exit, SYS_exit_group,
        SYS_rt_sigaction, SYS_rt_sigprocmask, SYS_rt_sigreturn, SYS_sigreturn, SYS_sigaltstack, SYS_getpid, SYS_gettid,
        SYS_getppid, SYS_sched_yield, SYS_sched_getaffinity, SYS_nanosleep, SYS_restart_syscall, SYS_clock_nanosleep, SYS_getrandom,
#ifdef SYS_clock_gettime64
        SYS_clock_gettime64,
#endif
#ifdef SYS_futex_time64
        SYS_futex_time64,
#endif
#ifdef SYS_clock_nanosleep_time64
        SYS_clock_nanosleep_time64,
#endif
#ifdef SYS_rseq
        SYS_rseq,
#endif
#ifdef SYS_membarrier
        SYS_membarrier,
#endif
    };
    const int count = static_cast<int>(sizeof allowed / sizeof allowed[0]);
    static struct sock_filter code[sizeof allowed / sizeof allowed[0] * 2 + 16];
    int n = 0;
    code[n++] = BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, arch));
    code[n++] = BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, AUDIT_ARCH_I386, 1, 0);
    code[n++] = BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EPERM);
    code[n++] = BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, nr));
    for (int i = 0; i < count; i++)
    {
        code[n++] = BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, static_cast<uint32_t>(allowed[i]), 0, 1);
        code[n++] = BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW);
    }

    // a signal to this program's own threads only
    code[n++] = BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, SYS_tgkill, 0, 4);
    code[n++] = BPF_STMT(BPF_LD | BPF_W | BPF_ABS, offsetof(struct seccomp_data, args));
    code[n++] = BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, static_cast<uint32_t>(getpid()), 0, 1);
    code[n++] = BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ALLOW);
    code[n++] = BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EPERM);
    const uint32_t clone3 = 435;
    code[n++] = BPF_JUMP(BPF_JMP | BPF_JEQ | BPF_K, clone3, 0, 1);
    code[n++] = BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | ENOSYS);
    code[n++] = BPF_STMT(BPF_RET | BPF_K, SECCOMP_RET_ERRNO | EPERM);
    struct sock_fprog program;
    program.len = static_cast<unsigned short>(n);
    program.filter = code;
    return prctl(PR_SET_NO_NEW_PRIVS, 1, 0, 0, 0) == 0 && prctl(PR_SET_SECCOMP, SECCOMP_MODE_FILTER, &program, 0, 0) == 0;
#else
    return false;
#endif
}

extern "C"
{
    int rw_abi_version(void);
    int rw_init(const rw_host_api*, const rw_config*);
    int rw_start(uint64_t);
    int rw_run_until(uint64_t);
    void rw_stop(void);
    void rw_pin_changed(int, int, uint64_t);
    int rw_serial_rx(int, const uint8_t*, int);
    uint64_t rw_now_ns(void);
    int rw_status_message(char*, int);
    void rw_memory(uint64_t*, uint64_t*);
    void rw_set_breakpoints(const int*, int);
    void rw_break_next(void);
    int rw_break_where(void);
    void rw_resume(void);
    uint64_t rw_next_due(void);
    void rw_skipped(uint64_t, uint64_t);
}

int g_refused = 2;
bool g_sandboxed;

// Maps the shared file and shuts the program in, before anything of the sketch runs: its global objects are made after the
// pre-initialisers and before main().
void Shut(int argc, char** argv, char**)
{
    if (argc < 2) return;
    g_refused = 3;
    g_parent = getppid();
    int fd = open(argv[1], O_RDWR | O_CLOEXEC);
    if (fd < 0) return;
    void* at = mmap(nullptr, SectionSize, PROT_READ | PROT_WRITE, MAP_SHARED, fd, 0);
    close(fd);
    if (at == MAP_FAILED) return;
    g_mem = static_cast<uint8_t*>(at);
    if (*Word(0) != Magic || *Word(4) != LayoutVersion) return;

    struct rlimit memory = { 1ul << 30, 1ul << 30 }, none = { 0, 0 };   // a real ESP32 has 520 KB; this is only a guard
    setrlimit(RLIMIT_AS, &memory);
    setrlimit(RLIMIT_CORE, &none);
    g_spin = sysconf(_SC_NPROCESSORS_ONLN) > 1;
    for (int other = 0; other < 256; other++) close(other);   // nothing of the app's stays open in the sketch
    g_sandboxed = !(argc > 2 && strcmp(argv[2], "open") == 0) && Sandbox();
    g_refused = 0;
}

__attribute__((section(".preinit_array"), used)) void (*g_shut)(int, char**, char**) = Shut;

// Binds the sketch linked with this program; 0, or the exit code.
int Open(int, char**, Packet& ready)
{
    if (g_refused != 0) return g_refused;
    ready.i0 = g_sandboxed ? 1 : 0;
    g_abi = rw_abi_version;
    g_init = rw_init;
    g_start = rw_start;
    g_run_until = rw_run_until;
    g_stop = rw_stop;
    g_pin_changed = rw_pin_changed;
    g_serial_rx = rw_serial_rx;
    g_now = rw_now_ns;
    g_status = rw_status_message;
    g_memory = rw_memory;
    g_set_breaks = rw_set_breakpoints;
    g_break_next = rw_break_next;
    g_break_where = rw_break_where;
    g_resume = rw_resume;
    g_next_due = rw_next_due;
    g_skipped = rw_skipped;
    return 0;
}
#endif

}   // namespace

#ifdef _WIN32
int wmain(int argc, wchar_t** argv)
#else
int main(int argc, char** argv)
#endif
{
    Packet ready = {};
    ready.op = UpReady;
    int refused = Open(argc, argv, ready);
    if (refused != 0) return refused;

    g_api.abi_version = RW_ABI_VERSION;
    g_api.struct_size = sizeof(rw_host_api);
    g_api.user = nullptr;
    g_api.log = CbLog;
    g_api.pin_mode = CbPinMode;
    g_api.digital_write = CbDigitalWrite;
    g_api.digital_read = CbDigitalRead;
    g_api.analog_read = CbAnalogRead;
    g_api.pwm_write = CbPwmWrite;
    g_api.dac_write = CbDacWrite;
    g_api.touch_read = CbTouchRead;
    g_api.serial_begin = CbSerialBegin;
    g_api.serial_write = CbSerialWrite;
    g_api.i2c_start = CbI2cStart;
    g_api.i2c_write = CbI2cWrite;
    g_api.i2c_read = CbI2cRead;
    g_api.i2c_stop = CbI2cStop;
    g_api.system_event = CbSystemEvent;
    g_api.radio_request = CbRadioRequest;

    ready.l0 = 0;
    ready.l1 = g_abi();
    Post(ready);

    static uint8_t rx[DataSize];
    for (;;)
    {
        if (!WaitHost()) return 6;
        Fence();
        Packet c = *Down();
        Packet r = {};
        r.op = UpDone;
        if (c.l1 != 0 && g_skipped) g_skipped(static_cast<uint64_t>(c.l0), static_cast<uint64_t>(c.l1));   // [bos-dilim] slices not asked for
        switch (c.op)
        {
            case CmdInit:
            {
                rw_config cfg = {};
                size_t n = c.len > 0 ? static_cast<size_t>(c.len) : 0;
                memcpy(&cfg, g_mem + OffDownData, n < sizeof cfg ? n : sizeof cfg);
                r.l0 = g_init(&g_api, &cfg);
                break;
            }
            case CmdStart:
                r.l0 = g_start(c.u0);
                break;
            case CmdRunUntil:
                r.l0 = g_run_until(c.u0);
                r.l1 = static_cast<int64_t>(g_next_due && g_skipped ? g_next_due() : 0);
                break;
            case CmdStop:
                g_stop();
                break;
            case CmdPinChanged:
                g_pin_changed(c.i0, c.i1, c.u0);
                break;
            case CmdSerialRx:
            {
                int n = c.len < 0 ? 0 : c.len > static_cast<int>(DataSize) ? static_cast<int>(DataSize) : c.len;
                memcpy(rx, g_mem + OffDownData, static_cast<size_t>(n));
                r.l0 = g_serial_rx(c.i0, rx, n);
                break;
            }
            case CmdNow:
                break;
            case CmdStatus:
            {
                int cap = c.cap < 0 ? 0 : c.cap > static_cast<int>(DataSize) ? static_cast<int>(DataSize) : c.cap;
                r.l0 = cap > 0 ? g_status(reinterpret_cast<char*>(g_mem + OffUpData), cap) : 0;
                break;
            }
            case CmdMemory:
                if (g_memory)
                {
                    uint64_t heap = 0, stacks = 0;
                    g_memory(&heap, &stacks);
                    r.l0 = static_cast<int64_t>(heap);
                    r.l1 = static_cast<int64_t>(stacks);
                    r.i0 = 1;
                }

                break;
            case CmdBreak:   // [d8-7] i0: 1 set the breakpoints (len ints in the down data), 2 stop at the next line, 3 where it stands, 4 resume
                if (g_set_breaks && g_break_next && g_break_where && g_resume)
                {
                    r.i0 = 1;
                    if (c.i0 == 1)
                    {
                        int n = c.len < 0 ? 0 : c.len > static_cast<int>(DataSize / sizeof(int)) ? static_cast<int>(DataSize / sizeof(int)) : c.len;
                        g_set_breaks(reinterpret_cast<const int*>(g_mem + OffDownData), n);
                    }
                    else if (c.i0 == 2) g_break_next();
                    else if (c.i0 == 3) r.l0 = g_break_where();
                    else if (c.i0 == 4) g_resume();
                }

                break;
            case CmdExit:
                Quit(0);
            default:
                r.l0 = -1;
                break;
        }

        Post(r);
    }
}
