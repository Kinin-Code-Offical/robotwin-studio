/* [esp32-linux] What the scheduler (rw_runtime.cpp) needs of the operating system: one lock, condition variables, threads
   that can be ended from outside, crash capture and a private heap that knows each block's size. Win32 and POSIX.
   Included by rw_runtime.cpp only: <windows.h>'s macros clash with Arduino names. */
#ifndef RW_OS_H
#define RW_OS_H
#include <stdint.h>
#include <stddef.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <process.h>
#include <malloc.h>
#include <signal.h>
#else
#include <errno.h>
#include <pthread.h>
#include <setjmp.h>
#include <signal.h>
#include <time.h>
#include <ucontext.h>
#endif

namespace rw {
namespace os {

enum class Fault { Load, Store, Fetch, Divide, Stack, Illegal, Abort, Other };

struct FaultInfo {
    Fault kind = Fault::Other;
    unsigned long long address = 0;
    unsigned long code = 0;
};

/* The chip's own words for a crash (its Guru Meditation text). */
inline void describe(const FaultInfo& f, const char* task, char* out, size_t size) {
    switch (f.kind) {
    case Fault::Load:
    case Fault::Store:
    case Fault::Fetch:
        snprintf(out, size,
                 "Guru Meditation Error: Core  1 panic'ed (%s). Exception was unhandled.\r\nEXCVADDR: 0x%08llx",
                 f.kind == Fault::Store ? "StoreProhibited" : f.kind == Fault::Fetch ? "InstrFetchProhibited" : "LoadProhibited", f.address);
        break;
    case Fault::Divide:
        snprintf(out, size, "Guru Meditation Error: Core  1 panic'ed (IntegerDivideByZero). Exception was unhandled.");
        break;
    case Fault::Stack:
        snprintf(out, size, "***ERROR*** A stack overflow in task %s has been detected.", task);
        break;
    case Fault::Illegal:
        snprintf(out, size, "Guru Meditation Error: Core  1 panic'ed (IllegalInstruction). Exception was unhandled.");
        break;
    case Fault::Abort:
        snprintf(out, size, "abort() was called on core 1");
        break;
    default:
        snprintf(out, size, "Guru Meditation Error: Core  1 panic'ed (Unhandled exception 0x%08lX).", f.code);
        break;
    }
}

const size_t kStackSize = 1u << 20;

#ifdef _WIN32

/* ------------------------------------------------------------------------------------------------ Win32 */
typedef volatile LONG Counter;
inline void increment(Counter* c) { InterlockedIncrement(c); }
inline void decrement(Counter* c) { InterlockedDecrement(c); }

typedef volatile LONG64 Counter64;
inline void add(Counter64* c, long long n) { InterlockedAdd64(c, (LONG64)n); }
inline void set(Counter64* c, long long n) { InterlockedExchange64(c, (LONG64)n); }

inline uint64_t tick_ms() { return GetTickCount64(); }

/* [yuk-bekcisi] How long a thread has been on a core (ms). */
inline uint64_t busy_ms(HANDLE h) {
    FILETIME made, ended, kernel, user;
    if (!h || !GetThreadTimes(h, &made, &ended, &kernel, &user)) return 0;
    uint64_t k = ((uint64_t)kernel.dwHighDateTime << 32) | kernel.dwLowDateTime, u = ((uint64_t)user.dwHighDateTime << 32) | user.dwLowDateTime;
    return (k + u) / 10000;
}

struct Mutex {
    CRITICAL_SECTION cs;
    void init() { InitializeCriticalSection(&cs); }
    void lock() { EnterCriticalSection(&cs); }
    void unlock() { LeaveCriticalSection(&cs); }
};

struct Cond {
    CONDITION_VARIABLE cv;
    void init() { InitializeConditionVariable(&cv); }
    void wait(Mutex& m) { SleepConditionVariableCS(&cv, &m.cs, INFINITE); }
    void wait_ms(Mutex& m, unsigned ms) { SleepConditionVariableCS(&cv, &m.cs, ms); }
    void wake() { WakeConditionVariable(&cv); }
};

inline BOOL CALLBACK once_entry(PINIT_ONCE, PVOID fn, PVOID*) {
    reinterpret_cast<void (*)()>(fn)();
    return TRUE;
}

struct Once {
    INIT_ONCE once;
    void run(void (*fn)()) { InitOnceExecuteOnce(&once, once_entry, reinterpret_cast<PVOID>(fn), nullptr); }
};
#define RW_ONCE_INIT { INIT_ONCE_STATIC_INIT }

typedef unsigned (__stdcall *ThreadEntry)(void*);
#define RW_THREAD_ENTRY unsigned __stdcall
#define RW_THREAD_RETURN return 0

inline void hijacked_exit() { _endthreadex(0xDEAD); }

struct Thread {
    HANDLE h = nullptr;

    bool start(ThreadEntry entry, void* arg) {
        h = reinterpret_cast<HANDLE>(_beginthreadex(nullptr, (unsigned)kStackSize, entry, arg, STACK_SIZE_PARAM_IS_A_RESERVATION, nullptr));
        return h != nullptr;
    }

    bool valid() const { return h != nullptr; }

    uint64_t busy() const { return busy_ms(h); }

    bool join(unsigned ms) { return WaitForSingleObject(h, ms) == WAIT_OBJECT_0; }

    void close() {
        if (h) CloseHandle(h);
        h = nullptr;
    }

    /* Removes a thread that does not stop cooperatively (it is spinning in sketch code); in_api: it is inside the HAL now. */
    void kill(const Counter* in_api) {
        for (int attempt = 0; attempt < 100; attempt++) {
            if (join(0)) return;
            if (SuspendThread(h) == (DWORD)-1) break;
            if (*in_api == 0) {
                CONTEXT ctx;
                memset(&ctx, 0, sizeof ctx);
                ctx.ContextFlags = CONTEXT_CONTROL;
                if (GetThreadContext(h, &ctx)) {
                    // Redirect it to _endthreadex so the CRT and the CLR see a normal thread exit.
#if defined(_M_ARM64)
                    // [kurulum-arm64] ARM64: the stack stays 16-byte aligned (a call pushes no return address; it is in LR)
                    ctx.Sp = (ctx.Sp - 1024) & ~(DWORD64)15;
                    ctx.Pc = (DWORD64)(void*)&hijacked_exit;
                    ctx.Lr = 0;
#else
                    DWORD64 sp = ((ctx.Rsp - 1024) & ~(DWORD64)15) - 8;
                    ctx.Rsp = sp;
                    ctx.Rip = (DWORD64)(void*)&hijacked_exit;
#endif
                    if (SetThreadContext(h, &ctx)) {
                        ResumeThread(h);
                        if (join(2000)) return;
                        SuspendThread(h);
                    }
                }

                TerminateThread(h, 0xDEAD);
                join(2000);
                return;
            }

            ResumeThread(h);
            join(20);
        }

        TerminateThread(h, 0xDEAD);
        join(2000);
    }
};

/* [cizim-lif] A stack of its own on the thread that switches to it (a Windows fiber): the baton goes from one task to another in a
   few instructions, where waking another thread takes microseconds and on a busy computer milliseconds. */
struct Fiber {
    void* f = nullptr;

    bool make(LPFIBER_START_ROUTINE entry, void* arg) {
        f = CreateFiberEx(0, kStackSize, FIBER_FLAG_FLOAT_SWITCH, entry, arg);
        return f != nullptr;
    }

    void close() {
        if (f) DeleteFiber(f);
        f = nullptr;
    }
};

inline void* this_fiber() { return IsThreadAFiber() ? GetCurrentFiber() : ConvertThreadToFiberEx(nullptr, FIBER_FLAG_FLOAT_SWITCH); }

extern "C" {
void** __cdecl __current_exception(void);
void** __cdecl __current_exception_context(void);
int* __cdecl __processing_throw(void);
}

/* What the C++ library keeps per thread of the exception being handled: each task has its own. */
struct Handling {
    void *exception = nullptr, *context = nullptr;
    int throwing = 0;
    static Handling take() {
        Handling h;
        h.exception = *__current_exception();
        h.context = *__current_exception_context();
        h.throwing = *__processing_throw();
        return h;
    }
    void put() const {
        *__current_exception() = exception;
        *__current_exception_context() = context;
        *__processing_throw() = throwing;
    }
};

/* Makes a thread that has been computing for too long go on in fn (which never returns), if ready() still says so once it stands. */
inline bool seize(HANDLE h, bool (*ready)(), void (*fn)()) {
    if (SuspendThread(h) == (DWORD)-1) return false;
    bool done = false;
    if (ready()) {
        CONTEXT ctx;
        memset(&ctx, 0, sizeof ctx);
        ctx.ContextFlags = CONTEXT_CONTROL;
        if (GetThreadContext(h, &ctx)) {
#if defined(_M_ARM64)
            ctx.Sp = (ctx.Sp - 1024) & ~(DWORD64)15;
            ctx.Pc = (DWORD64)(void*)fn;
            ctx.Lr = 0;
#else
            ctx.Rsp = ((ctx.Rsp - 1024) & ~(DWORD64)15) - 8;
            ctx.Rip = (DWORD64)(void*)fn;
#endif
            done = SetThreadContext(h, &ctx) != 0;
        }
    }

    ResumeThread(h);
    return done;
}

/* [olum-dili] abort(), a failed terminate(): the C library ends the process at once, the app's own when the sketch runs in it.
   In a task it is a crash of the chip like the others. */
const DWORD kAborted = 0xE0525742;

inline bool& in_task() {
    static thread_local bool in = false;
    return in;
}

inline void __cdecl on_abort(int) {
    if (!in_task()) return;   // not the sketch's: abort() goes on as it would have
    signal(SIGABRT, on_abort);   // (each abort() takes the handler off)
    RaiseException(kAborted, EXCEPTION_NONCONTINUABLE, 0, nullptr);
}

inline int fault_filter(EXCEPTION_POINTERS* ep, FaultInfo* out) {
    DWORD code = ep->ExceptionRecord->ExceptionCode;
    if (code == 0xE06D7363) return EXCEPTION_CONTINUE_SEARCH;  // C++ exception: handled by catch blocks
    out->code = code;
    switch (code) {
    case EXCEPTION_ACCESS_VIOLATION: {
        ULONG_PTR kind = ep->ExceptionRecord->NumberParameters > 1 ? ep->ExceptionRecord->ExceptionInformation[0] : 0;
        out->address = ep->ExceptionRecord->NumberParameters > 1 ? ep->ExceptionRecord->ExceptionInformation[1] : 0;
        out->kind = kind == 1 ? Fault::Store : kind == 8 ? Fault::Fetch : Fault::Load;
        break;
    }
    case kAborted: out->kind = Fault::Abort; break;
    case EXCEPTION_INT_DIVIDE_BY_ZERO: out->kind = Fault::Divide; break;
    case EXCEPTION_STACK_OVERFLOW: out->kind = Fault::Stack; break;
    case EXCEPTION_ILLEGAL_INSTRUCTION:
    case EXCEPTION_PRIV_INSTRUCTION: out->kind = Fault::Illegal; break;
    default: out->kind = Fault::Other; break;
    }

    return EXCEPTION_EXECUTE_HANDLER;
}

/* Runs fn(arg); a crash in it is described by on_fault and ends it. False: the thread was ended from outside (kill()). */
template <class T> bool guarded(void (*fn)(T*), T* arg, const Counter*, void (*on_fault)(T*, const FaultInfo&)) {
    FaultInfo f;
    signal(SIGABRT, on_abort);
    in_task() = true;
    /* [yigin-payi] What looks at a fault runs on the stack it happened on. After an overflow the system leaves it a few KB, and what it
       needs is the computer's (the processor's registers alone are kilobytes): too little, and the whole process ended there. */
    ULONG room = 64 * 1024;
    SetThreadStackGuarantee(&room);
    __try {
        fn(arg);
    } __except (fault_filter(GetExceptionInformation(), &f)) {
        if (GetExceptionCode() == EXCEPTION_STACK_OVERFLOW) _resetstkoflw();
        on_fault(arg, f);
    }

    in_task() = false;
    return true;
}

/* The private heap: a watchdog-killed thread may die while holding a heap lock; the sketch's allocations live in a heap
   that disappears with the DLL. size() is what was asked for. */
struct Heap {
    HANDLE h = nullptr;
    bool open() {
        if (h) return true;
        HANDLE made = HeapCreate(0, 0, 0);
        if (InterlockedCompareExchangePointer(&h, made, nullptr) != nullptr) {
            HeapDestroy(made);
            return false;
        }

        return true;
    }
    void destroy() {
        if (h) HeapDestroy(h);
        h = nullptr;
    }
    void* alloc(size_t n) { return HeapAlloc(h, 0, n); }
    void* resize(void* p, size_t n) { return HeapReAlloc(h, 0, p, n); }
    void release(void* p) { HeapFree(h, 0, p); }
    size_t size(void* p) { return HeapSize(h, 0, p); }
};

#else

/* ------------------------------------------------------------------------------------------------ POSIX */
typedef volatile int Counter;
inline void increment(Counter* c) { __atomic_add_fetch(c, 1, __ATOMIC_SEQ_CST); }
inline void decrement(Counter* c) { __atomic_sub_fetch(c, 1, __ATOMIC_SEQ_CST); }

typedef volatile long long Counter64;
inline void add(Counter64* c, long long n) { __atomic_add_fetch(c, n, __ATOMIC_SEQ_CST); }
inline void set(Counter64* c, long long n) { __atomic_store_n(c, n, __ATOMIC_SEQ_CST); }

inline uint64_t tick_ms() {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (uint64_t)t.tv_sec * 1000ull + (uint64_t)t.tv_nsec / 1000000ull;
}

inline struct timespec after(clockid_t clock, unsigned ms) {
    struct timespec t;
    clock_gettime(clock, &t);
    long ns = t.tv_nsec + (long)(ms % 1000) * 1000000L;
    t.tv_sec += ms / 1000 + ns / 1000000000L;
    t.tv_nsec = ns % 1000000000L;
    return t;
}

struct Mutex {
    pthread_mutex_t m;
    void init() {
        pthread_mutexattr_t a;
        pthread_mutexattr_init(&a);
        pthread_mutexattr_settype(&a, PTHREAD_MUTEX_RECURSIVE);   // as a critical section is
        pthread_mutex_init(&m, &a);
        pthread_mutexattr_destroy(&a);
    }
    void lock() { pthread_mutex_lock(&m); }
    void unlock() { pthread_mutex_unlock(&m); }
};

struct Cond {
    pthread_cond_t cv;
    void init() {
        pthread_condattr_t a;
        pthread_condattr_init(&a);
        pthread_condattr_setclock(&a, CLOCK_MONOTONIC);
        pthread_cond_init(&cv, &a);
        pthread_condattr_destroy(&a);
    }
    void wait(Mutex& m) { pthread_cond_wait(&cv, &m.m); }
    void wait_ms(Mutex& m, unsigned ms) {
        struct timespec t = after(CLOCK_MONOTONIC, ms);
        pthread_cond_timedwait(&cv, &m.m, &t);
    }
    void wake() { pthread_cond_signal(&cv); }
};

struct Once {
    pthread_once_t once;
    void run(void (*fn)()) { pthread_once(&once, fn); }
};
#define RW_ONCE_INIT { PTHREAD_ONCE_INIT }

typedef void* (*ThreadEntry)(void*);
#define RW_THREAD_ENTRY void*
#define RW_THREAD_RETURN return nullptr

inline int kill_signal() { return SIGRTMIN + 6; }

struct Thread {
    pthread_t h{};
    bool started = false;
    bool joined = false;

    bool start(ThreadEntry entry, void* arg) {
        pthread_attr_t a;
        pthread_attr_init(&a);
        pthread_attr_setstacksize(&a, kStackSize);
        started = pthread_create(&h, &a, entry, arg) == 0;
        pthread_attr_destroy(&a);
        return started;
    }

    bool valid() const { return started; }

    /* [yuk-bekcisi] How long it has been on a core (ms). */
    uint64_t busy() const {
        clockid_t c;
        struct timespec t;
        if (!started || pthread_getcpuclockid(h, &c) != 0 || clock_gettime(c, &t) != 0) return 0;
        return (uint64_t)t.tv_sec * 1000ull + (uint64_t)t.tv_nsec / 1000000ull;
    }

    bool join(unsigned ms) {
        if (joined) return true;
        struct timespec t = after(CLOCK_REALTIME, ms);
        joined = pthread_timedjoin_np(h, nullptr, &t) == 0;
        return joined;
    }

    void close() {
        if (started && !joined) pthread_detach(h);
        started = false;
    }

    /* Ends a thread that does not stop cooperatively: the signal's handler leaves guarded() unless the thread is inside the
       HAL or its heap just then (asked again a little later). */
    void kill(const Counter*) {
        for (int attempt = 0; attempt < 100; attempt++) {
            if (join(0)) return;
            pthread_kill(h, kill_signal());
            if (join(20)) return;
        }
    }
};

/* What the running thread's guarded() is: where a crash or a kill jumps back to. */
struct Guard {
    sigjmp_buf back;
    const Counter* in_api = nullptr;
    uintptr_t stack_low = 0;
    volatile int why = 0;   // 1 a crash, 2 killed
    FaultInfo fault;
};

inline Guard*& current_guard() {
    static __thread Guard* g = nullptr;
    return g;
}

inline void on_signal(int sig, siginfo_t* info, void* context) {
    Guard* g = current_guard();
    int saved = errno;
    if (sig == kill_signal()) {
        if (g && *g->in_api == 0) {
            g->why = 2;
            siglongjmp(g->back, 1);
        }

        errno = saved;
        return;
    }

    if (!g) {   // not the sketch's: the process ends as it would have
        signal(sig, SIG_DFL);
        return;
    }

    FaultInfo f;
    f.code = (unsigned long)sig;
    if (sig == SIGABRT) {
        f.kind = Fault::Abort;
    } else if (sig == SIGFPE) {
        f.kind = Fault::Divide;
    } else if (sig == SIGILL) {
        f.kind = Fault::Illegal;
    } else {
        uintptr_t at = reinterpret_cast<uintptr_t>(info->si_addr);
        f.address = at;
        f.kind = Fault::Load;
#if defined(__i386__) || defined(__x86_64__)
        const ucontext_t* uc = static_cast<const ucontext_t*>(context);
        unsigned long err = (unsigned long)uc->uc_mcontext.gregs[REG_ERR];
        f.kind = err & 0x10 ? Fault::Fetch : err & 0x2 ? Fault::Store : Fault::Load;
#else
        (void)context;
#endif
        // the guard page below the thread's stack, or a large frame that stepped over it
        if (g->stack_low && at < g->stack_low + 4096 && at + 65536 > g->stack_low) f.kind = Fault::Stack;
    }

    g->fault = f;
    g->why = 1;
    siglongjmp(g->back, 1);
}

inline void install_signals() {
    struct sigaction a;
    memset(&a, 0, sizeof a);
    a.sa_sigaction = on_signal;
    a.sa_flags = SA_SIGINFO | SA_ONSTACK;
    sigemptyset(&a.sa_mask);
    const int signals[] = {SIGSEGV, SIGBUS, SIGFPE, SIGILL, SIGABRT, kill_signal()};
    for (int s : signals) sigaction(s, &a, nullptr);
}

template <class T> bool guarded(void (*fn)(T*), T* arg, const Counter* in_api, void (*on_fault)(T*, const FaultInfo&)) {
    static pthread_once_t once = PTHREAD_ONCE_INIT;
    pthread_once(&once, install_signals);
    const size_t kSignalStack = 65536;   // a stack overflow is reported from a stack of its own
    stack_t alt;
    memset(&alt, 0, sizeof alt);
    alt.ss_sp = (malloc)(kSignalStack);
    alt.ss_size = kSignalStack;
    if (alt.ss_sp) sigaltstack(&alt, nullptr);

    Guard guard;   // in this frame: nothing of it comes from the chip's heap
    Guard* g = &guard;
    g->in_api = in_api;
    uintptr_t here = reinterpret_cast<uintptr_t>(&alt);
    g->stack_low = here > kStackSize ? here - kStackSize : 0;   // replaced by the exact one below
#if defined(__linux__)
    pthread_attr_t a;
    if (pthread_getattr_np(pthread_self(), &a) == 0) {
        void* low = nullptr;
        size_t size = 0;
        if (pthread_attr_getstack(&a, &low, &size) == 0) g->stack_low = reinterpret_cast<uintptr_t>(low);
        pthread_attr_destroy(&a);
    }
#endif
    current_guard() = g;
    if (sigsetjmp(g->back, 1) == 0) {
        fn(arg);
        current_guard() = nullptr;
    } else {
        current_guard() = nullptr;
        if (guard.why == 1) on_fault(arg, guard.fault);
    }

    stack_t off;
    memset(&off, 0, sizeof off);
    off.ss_flags = SS_DISABLE;
    sigaltstack(&off, nullptr);
    (free)(alt.ss_sp);
    return guard.why != 2;
}

/* The process is the sketch's own, so its blocks come from the C library's heap; each keeps the size it was asked for, so
   what the chip's heap holds counts the same on both systems. */
struct Heap {
    struct alignas(16) Head {
        size_t size;
    };
    bool open() { return true; }
    void destroy() {}
    static Head* head(void* p) { return static_cast<Head*>(p) - 1; }
    void* alloc(size_t n) {
        if (n > (size_t)-1 - sizeof(Head)) return nullptr;
        Head* h = static_cast<Head*>((malloc)(n + sizeof(Head)));
        if (!h) return nullptr;
        h->size = n;
        return h + 1;
    }
    void* resize(void* p, size_t n) {
        if (n > (size_t)-1 - sizeof(Head)) return nullptr;
        Head* h = static_cast<Head*>((realloc)(head(p), n + sizeof(Head)));
        if (!h) return nullptr;
        h->size = n;
        return h + 1;
    }
    void release(void* p) { (free)(head(p)); }
    size_t size(void* p) { return head(p)->size; }
};

#endif

}  // namespace os
}  // namespace rw
#endif /* RW_OS_H */
