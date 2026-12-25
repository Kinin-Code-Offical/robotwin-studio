/*
 * RoboTwin ESP32 simulation runtime: exported C ABI, simulated-time scheduler,
 * cooperative tasks, interrupt/timer dispatch, watchdog, crash capture, heap.
 *
 * Execution model
 * ---------------
 * Every sketch task (loopTask running setup()/loop(), FreeRTOS tasks and the
 * system task that runs interrupt handlers and timer callbacks) is an operating
 * system thread (rw_os.h), but only one of them - or the host - runs at any moment:
 * control is handed over like a baton under one lock. Simulated time g_now is
 * shared (one CPU). The host calls rw_run_until(t); tasks then run until all of
 * them are blocked past t (delay, waits) or their charged execution time passes
 * t, at which point the host gets the baton back and steps the circuit.
 *
 * [cizim-lif] In the sketch's own process on Windows (rw_one_thread) the tasks are fibers of the host's thread instead:
 * the same baton, handed over without waking anybody; a watching thread takes it from a task that hangs.
 *
 * A task that never calls into the API cannot be preempted; if it keeps the
 * baton for longer than rw_config.watchdog_ms on a core,
 * rw_run_until() reports RW_STATUS_WATCHDOG and rw_stop() removes the thread.
 */
#include "rw_os.h"
#include <stdio.h>
#include <stdarg.h>
#include <string.h>
#include <exception>
#include <new>
#include <vector>
#include "rw_internal.h"

#ifdef ROBOTWIN_RP2040
void rw_core1_main();   // [rp2040] rw_rp2040.cpp
bool rw_has_core1();
#endif

#ifdef _WIN32
#define RW_EXPORT extern "C" __declspec(dllexport)
#else
#define RW_EXPORT extern "C"   // [esp32-linux] linked with the sketch host into one program
#endif

void setup(void);
void loop(void);

extern RW_THREAD_LOCAL uint32_t rw_pending_cycles;   // [h-esp32-hesap-zamani] defined below, outside rw

namespace rw {

rw_host_api api;
rw_config config;
bool has_api = false;

namespace {

const uint64_t kTickNs = 1000000ull;  // FreeRTOS tick: round-robin time slice

struct AbortSketch {};
struct TaskExit {};

struct Task {
    os::Thread thread;
#ifdef _WIN32
    os::Fiber fiber;
#endif
    os::Cond cv;
    bool go = false;
    bool finished = false;
    bool kill = false;
    bool suspended = false;
    bool is_sys = false;
    bool signaled = false;
    uint64_t wake = 0;
    const void* wait_obj = nullptr;
    int prio = 1;
    uint32_t stack = 0;   // bytes of stack the sketch asked for: on the chip they come from the heap
    uint64_t seq = 0;
    uint64_t slice_start = 0;
    void (*fn)(void*) = nullptr;
    void* arg = nullptr;
    char name[32] = {0};
    os::Counter in_api = 0;
    uint32_t notify[2] = {0, 0};  // FreeRTOS task notification: value, pending
    uint64_t pending_cycles = 0;  // [h-esp32-hesap-zamani] the sketch's own computing, not charged yet (cycles)
    uint64_t api_at = 0;          // [h-esp32-hesap-zamani] simulated time of its last Arduino call (its task watchdog's feed)
};

os::Once g_init_once = RW_ONCE_INIT;
os::Mutex g_cs;
os::Cond g_host_cv;

void init_sched() {
    g_cs.init();
    g_host_cv.init();
}

void sched_init() { g_init_once.run(init_sched); }

struct Lock {
    Lock() { sched_init(); g_cs.lock(); }
    ~Lock() { g_cs.unlock(); }
    Lock(const Lock&) = delete;
    Lock& operator=(const Lock&) = delete;
};

std::vector<Task*> g_tasks;
Task* g_sys = nullptr;
Task* g_loop = nullptr;
Task* g_running = nullptr;
bool g_host_turn = true;
bool g_started = false;
bool g_stopping = false;
volatile bool g_stopping_flag = false;
bool g_one_thread = false;   // [cizim-lif] the tasks are fibers of the host's thread
bool g_crashed = false;
bool g_hung = false;
volatile bool g_sim_wdt = false;   // [h-esp32-hesap-zamani] a task computed past its watchdog (simulated time)
char g_sim_wdt_name[32] = {0};
uint64_t g_now = 0;
uint64_t g_limit = 0;
uint64_t g_seq = 0;
uint64_t g_preempt_at = UINT64_MAX;
bool g_preempt_hint = false;
os::Counter64 g_last_api_tick = 0;
int g_status = RW_STATUS_OK;
char g_status_msg[2048];
thread_local Task* t_self = nullptr;
thread_local int t_isr_depth = 0;

struct IsrItem { isr_fn fn; void* arg; };
struct TimedItem { uint64_t at; int id; isr_fn fn; void* arg; };
std::vector<IsrItem> g_isr_queue;
std::vector<TimedItem> g_timed;
int g_next_event_id = 1;
bool g_irq_enabled = true;
uint64_t g_sys_due = UINT64_MAX;

inline void touch_watchdog() { os::set(&g_last_api_tick, (long long)os::tick_ms()); }

void update_sys_due() {
    uint64_t due = UINT64_MAX;
    if (g_irq_enabled && !g_isr_queue.empty()) {
        due = 0;
    } else {
        for (const TimedItem& e : g_timed) if (e.at < due) due = e.at;
    }
    g_sys_due = due;
}

inline bool eligible(const Task* t) { return !t->finished && !t->suspended; }

void compute_preempt_at(const Task* cur) {
    uint64_t at = UINT64_MAX;
    for (const Task* u : g_tasks) {
        if (u == cur || u->is_sys || !eligible(u) || u->prio <= cur->prio) continue;
        if (u->wake < at) at = u->wake;
    }
    g_preempt_at = at;
}

Task* pick_next() {
    if (g_crashed || g_stopping) return nullptr;
    if (g_sys) g_sys->wake = g_sys_due;
    uint64_t earliest = UINT64_MAX;
    for (const Task* t : g_tasks) {
        if (eligible(t) && t->wake < earliest) earliest = t->wake;
    }
    if (earliest == UINT64_MAX) return nullptr;
    uint64_t at = earliest > g_now ? earliest : g_now;
    if (at > g_limit) return nullptr;
    Task* best = nullptr;
    for (Task* t : g_tasks) {
        if (!eligible(t) || t->wake > at) continue;
        if (!best) { best = t; continue; }
        if (t->is_sys != best->is_sys) { if (t->is_sys) best = t; continue; }
        if (t->prio != best->prio) { if (t->prio > best->prio) best = t; continue; }
        if (t->seq < best->seq) best = t;
    }
    return best;
}

void hand_to(Task* next) {
    if (!next) {
        g_running = nullptr;
        g_host_turn = true;
        g_host_cv.wake();
        return;
    }

    if (next->wake > g_now) g_now = next->wake;
    next->seq = ++g_seq;
    next->slice_start = g_now;
    compute_preempt_at(next);
    g_running = next;
    next->go = true;
    next->cv.wake();
}

#ifdef _WIN32
/* [cizim-lif] */
void* g_host_fiber = nullptr;
HANDLE g_host_thread = nullptr, g_watch = nullptr, g_watch_end = nullptr;

/* Gives the thread to whoever has the baton (from: the calling task, null the host); returns once it is the caller's again. */
void pass_on(Task* from) {
    os::Handling handling = os::Handling::take();
    int depth = t_isr_depth;
    uint32_t cycles = ::rw_pending_cycles;
    SwitchToFiber(g_host_turn || !g_running ? g_host_fiber : g_running->fiber.f);
    t_self = from;
    t_isr_depth = depth;
    ::rw_pending_cycles = cycles;
    os::in_task() = from != nullptr;
    handling.put();
}
#endif

void wait_turn(Task* t) {
#ifdef _WIN32
    if (g_one_thread)
        while (!t->go && !g_stopping) pass_on(t);
    else
#endif
    while (!t->go && !g_stopping) t->cv.wait(g_cs);
    t->go = false;
    if (g_stopping) throw AbortSketch();
    touch_watchdog();
    if (t->kill) throw TaskExit();
}

/* A task that waited inside an Arduino call has not been computing: its task watchdog counts from the call's end, not from
   its start (a network query of 3 s is no hang). */
inline void fed(Task* t) { t->api_at = g_now; }

/* The calling task gives up the CPU (its wake time is already set). Lock held. */
void switch_away(Task* t) {
    g_preempt_hint = false;
    Task* next = pick_next();
    if (next == t) {
        if (t->wake > g_now) g_now = t->wake;
        t->slice_start = g_now;
        compute_preempt_at(t);
        return;
    }

    hand_to(next);
    wait_turn(t);
}

bool has_ready_peer(const Task* t) {
    for (const Task* u : g_tasks) {
        if (u != t && !u->is_sys && eligible(u) && u->prio >= t->prio && u->wake <= g_now) return true;
    }
    return false;
}

void report(int status, const char* format, ...) {
    va_list ap;
    va_start(ap, format);
    vsnprintf(g_status_msg, sizeof g_status_msg, format, ap);
    va_end(ap);
    g_status = status;
}

void report_crash(const Task* t, const char* what) {
    g_crashed = true;
    report(RW_STATUS_CRASHED, "%s\r\n(simulator: in task %s at %.6f s)", what, t ? t->name : "?",
           (double)(g_now - config.time_origin_ns) * 1e-9);
}

void on_fault(Task* t, const os::FaultInfo& f) {
    char what[512];
    os::describe(f, t ? t->name : "?", what, sizeof what);
    report_crash(t, what);
}

void run_task_cpp(Task* t) {
    try {
        {
            Lock l;
            wait_turn(t);
        }
        t->fn(t->arg);
    } catch (AbortSketch&) {
    } catch (TaskExit&) {
    } catch (std::exception& e) {
        char what[512];
        snprintf(what, sizeof what, "abort() was called: unhandled C++ exception: %s", e.what());
        report_crash(t, what);
    } catch (...) {
        report_crash(t, "abort() was called: unhandled C++ exception");
    }
}

/* A task from its start to its end; the baton goes on. */
void run_task(Task* t) {
    t_self = t;
    if (!os::guarded(run_task_cpp, t, &t->in_api, on_fault)) return;   // ended from outside: rw_stop() waits for it
    Lock l;
    t->finished = true;
    if (g_running == t && !g_stopping) {
        if (g_crashed) {
            g_running = nullptr;
            g_host_turn = true;
            g_host_cv.wake();
        } else {
            hand_to(pick_next());
        }
    }
}

RW_THREAD_ENTRY task_entry(void* p) {
    run_task(static_cast<Task*>(p));
    RW_THREAD_RETURN;
}

/* [yuk-bekcisi] What the thread that has the baton has done since it last called the API, as the looks at it (every 50 ms) found it. */
long long g_seen_tick = -1;
Task* g_seen_task = nullptr;
uint64_t g_seen_busy = 0, g_moved_busy = 0, g_moved_at = 0;

uint64_t running_busy() {
#ifdef _WIN32
    if (g_one_thread) return os::busy_ms(g_host_thread);
#endif
    Task* t = g_running;
    return t ? t->thread.busy() : 0;
}

/* Whether it has kept the baton for longer than the watchdog allows. The time that counts is the time it was on a core: on a loaded
   computer it may wait its turn for seconds, and the board was reset for that. One that waits for something that never comes is on none:
   it is given up once it has not moved for five times as long. */
bool overdue() {
    long long tick = g_last_api_tick;
    uint64_t now = os::tick_ms(), busy = running_busy();
    if (tick != g_seen_tick || g_running != g_seen_task) {
        g_seen_tick = tick;
        g_seen_task = g_running;
        g_seen_busy = g_moved_busy = busy;
        g_moved_at = now;
    }

    if (busy != g_moved_busy) {
        g_moved_busy = busy;
        g_moved_at = now;
    }

    if (now - (uint64_t)tick <= config.watchdog_ms) return false;
    return busy - g_seen_busy + 60 >= config.watchdog_ms || now - g_moved_at > 5ull * config.watchdog_ms;   // (60 ms: a look's delay and the clock's own step)
}

/* A task kept the baton for longer than the watchdog allows. */
void report_hung() {
    g_hung = true;
    Task* t = g_running;
    unsigned long ms = (unsigned long)(uptime_ns() / 1000000ull);
    if (t && t->is_sys) {
        report(RW_STATUS_WATCHDOG,
               "Guru Meditation Error: Core  1 panic'ed (Interrupt wdt timeout on CPU1).\r\n"
               "(simulator: an interrupt handler ran for more than %u ms without returning)",
               config.watchdog_ms);
        return;
    }

    const char* name = t ? t->name : "loopTask";
    report(RW_STATUS_WATCHDOG,
           "E (%lu) task_wdt: Task watchdog got triggered. The following tasks did not reset the watchdog in time:\r\n"
           "E (%lu) task_wdt:  - %s (CPU 1)\r\n"
           "E (%lu) task_wdt: Tasks currently running:\r\n"
           "E (%lu) task_wdt: CPU 0: IDLE\r\n"
           "E (%lu) task_wdt: CPU 1: %s\r\n"
           "(simulator: %s ran for more than %u ms without calling the Arduino API, so simulated time could not advance)",
           ms, ms, name, ms, ms, ms, name, name, config.watchdog_ms);
}

#ifdef _WIN32
void CALLBACK fiber_entry(void* p) {
    Task* t = static_cast<Task*>(p);
    t_isr_depth = 0;
    ::rw_pending_cycles = 0;
    os::Handling().put();
    run_task(t);
    if (g_stopping) g_host_turn = true;
    for (;;) pass_on(t);
}

/* Where a hung task's fiber goes on: it leaves the thread to the host and is never switched to again. */
void left_by_hung() {
    g_host_turn = true;
    for (;;) SwitchToFiber(g_host_fiber);
}

bool hangs() { return !g_host_turn && g_running && g_running->in_api == 0 && overdue(); }

RW_THREAD_ENTRY watch_main(void*) {
    bool taken = false;   // (once: one that waits inside the system goes there when it comes back, and each time over took more of its stack)
    while (WaitForSingleObject(g_watch_end, 50) == WAIT_TIMEOUT) {
        if (g_host_turn) taken = false;
        else if (!taken && overdue()) taken = os::seize(g_host_thread, hangs, left_by_hung);
    }
    RW_THREAD_RETURN;
}

/* Runs the tasks until the baton is the host's again; false: one hung and was left behind. */
bool run_fibers() {
    while (!g_host_turn) pass_on(nullptr);
    if (!g_running || g_crashed) return true;
    report_hung();   // (whoever gives the baton back by itself leaves nobody running)
    return false;
}

void start_watch() {
    g_host_fiber = os::this_fiber();
    if (g_watch) return;
    DuplicateHandle(GetCurrentProcess(), GetCurrentThread(), GetCurrentProcess(), &g_host_thread, 0, FALSE, DUPLICATE_SAME_ACCESS);
    g_watch_end = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    g_watch = reinterpret_cast<HANDLE>(_beginthreadex(nullptr, 65536, watch_main, nullptr, STACK_SIZE_PARAM_IS_A_RESERVATION, nullptr));
}

void end_watch() {
    if (!g_watch) return;
    SetEvent(g_watch_end);
    WaitForSingleObject(g_watch, 3000);
    CloseHandle(g_watch);
    CloseHandle(g_watch_end);
    CloseHandle(g_host_thread);
    g_watch = g_watch_end = g_host_thread = nullptr;
}
#endif

Task* new_task(void (*fn)(void*), const char* name, int prio, bool is_sys) {
    Task* t = new Task();
    t->cv.init();
    t->fn = fn;
    t->prio = prio;
    t->is_sys = is_sys;
    t->wake = g_now;
    t->api_at = g_now;
    strncpy_s(t->name, sizeof t->name, name ? name : "task", _TRUNCATE);
    g_tasks.push_back(t);
#ifdef _WIN32
    if (g_one_thread) {
        if (!t->fiber.make(fiber_entry, t)) t->finished = true;
        return t;
    }
#endif
    if (!t->thread.start(task_entry, t)) t->finished = true;
    return t;
}

#ifdef ROBOTWIN_RP2040
/* [rp2040] the second core's task (rw_rp2040.cpp) */
void core1_task_main(void*) {
    ::rw_core1_main();
}
#endif

void loop_task_main(void*) {
    setup();
    for (;;) {
        twdt_loop_iteration();
        loop();
        run_serial_events();
        charge(cost(1000.0));  // loopTask bookkeeping per iteration (keeps an empty loop() advancing time)
    }
}

void sys_task_main(void*) {
    for (;;) {
        for (;;) {
            if (g_irq_enabled && !g_isr_queue.empty()) {
                IsrItem item = g_isr_queue.front();
                g_isr_queue.erase(g_isr_queue.begin());
                update_sys_due();
                t_isr_depth++;
                item.fn(item.arg);
                t_isr_depth--;
                continue;
            }

            int best = -1;
            for (int i = 0; i < (int)g_timed.size(); i++) {
                if (g_timed[i].at <= g_now && (best < 0 || g_timed[i].at < g_timed[best].at)) best = i;
            }

            if (best >= 0) {
                TimedItem e = g_timed[best];
                g_timed.erase(g_timed.begin() + best);
                update_sys_due();
                t_isr_depth++;
                e.fn(e.arg);
                t_isr_depth--;
                continue;
            }

            break;
        }

        Lock l;
        update_sys_due();
        g_sys->wake = g_sys_due;
        switch_away(g_sys);
    }
}

std::vector<int> g_log_once_keys;

/* ----------------------------------------------------------------- private heap */
os::Heap g_heap;
bool g_heap_open = false;
bool g_heap_dead = false;
os::Counter64 g_heap_bytes = 0;

void destroy_heap() {
    g_heap_dead = true;
    g_heap_open = false;
    g_heap.destroy();
}

bool heap() {
    if (!g_heap_open && !g_heap_dead) {
        if (g_heap.open()) atexit(destroy_heap);
        g_heap_open = true;
    }

    return g_heap_open;
}

/* [esp32-linux] A hung task is not ended while it holds the heap's lock. */
struct HeapScope {
    Task* t;
    HeapScope() : t(t_self) { if (t) os::increment(&t->in_api); }
    ~HeapScope() { if (t) os::decrement(&t->in_api); }
};

uint64_t g_rng = 0x9E3779B97F4A7C15ull;

}  // namespace

/* ======================================================================= public (rw::) */

uint64_t now_ns() { return g_now; }

uint64_t uptime_ns() { return g_now > config.time_origin_ns ? g_now - config.time_origin_ns : 0; }

uint64_t tick_deadline(uint32_t ticks) {
    uint64_t tick = uptime_ns() / 1000000ull;   // ticks since the scheduler started (the app's start)
    return config.time_origin_ns + (tick + ticks) * 1000000ull;
}

uint64_t deadline_ns(uint64_t ns) { return config.time_origin_ns + uptime_ns() + ns; }

uint64_t ms_to_ns(uint64_t ms) { return ms * 1000000ull; }

uint64_t cost(double ns) {
    double scale = config.cost_scale > 0.0 ? config.cost_scale : 1.0;
    double v = ns * scale;
    return v <= 0.0 ? 0 : (uint64_t)(v + 0.5);
}

bool g_port_registers_used = false;

static void advance(uint64_t ns);

/* An Arduino call's time: it feeds the task's watchdog (the simulated one: [h-esp32-hesap-zamani]). */
void charge(uint64_t ns) {
    Task* t = t_self;
    if (!t) return;
    t->api_at = g_now + ns;
    advance(ns);
}

static void advance(uint64_t ns) {
    Task* t = t_self;
    if (!t) return;
    t->pending_cycles += ::rw_pending_cycles;
    ::rw_pending_cycles = 0;
    if (t->pending_cycles) {
        // [h-esp32-hesap-zamani] the computing since the last charge, at the CPU's clock
        uint32_t mhz = cpu_mhz();
        ns += t->pending_cycles * 1000ull / (mhz ? mhz : 240);
        t->pending_cycles = 0;
    }
    if (g_port_registers_used) hal_port_settle();   // what a library wrote through a port register pointer, onto the pins
    touch_watchdog();
    g_now += ns;
    if (t->is_sys) return;  // interrupt handlers never switch away
    if (g_stopping_flag) throw AbortSketch();
    if (g_now <= g_limit && g_now < g_sys_due && g_now < g_preempt_at && !g_preempt_hint) {
        if (g_now - t->slice_start < kTickNs) return;
        Lock l;
        if (!has_ready_peer(t)) {
            t->slice_start = g_now;
            return;
        }

        t->wake = g_now;
        switch_away(t);
        return;
    }

    Lock l;
    t->wake = g_now;
    switch_away(t);
}

void sleep_until(uint64_t at) {
    Task* t = t_self;
    if (!t) return;
    touch_watchdog();
    if (t->is_sys) {  // delay() inside an interrupt handler: busy wait
        if (at > g_now) g_now = at;
        return;
    }

    Lock l;
    t->wake = at > g_now ? at : g_now;
    switch_away(t);
    fed(t);
}

void yield_task() {
    Task* t = t_self;
    if (!t || t->is_sys) return;
    touch_watchdog();
    Lock l;
    t->wake = g_now;
    switch_away(t);
    fed(t);
}

void wait_slice(uint64_t deadline) {
    uint64_t next = g_limit + 1;
    sleep_until(deadline < next ? deadline : next);
}

bool wait_on(const void* obj, uint64_t deadline) {
    Task* t = t_self;
    if (!t || t->is_sys) return false;
    touch_watchdog();
    Lock l;
    t->wait_obj = obj;
    t->signaled = false;
    t->wake = deadline;
    switch_away(t);
    fed(t);
    t->wait_obj = nullptr;
    return t->signaled;
}

void notify(const void* obj) {
    Lock l;
    for (Task* u : g_tasks) {
        if (u->wait_obj != obj || u->finished) continue;
        u->wait_obj = nullptr;
        u->signaled = true;
        u->wake = g_now;
        if (g_running && !g_running->is_sys && u->prio > g_running->prio) g_preempt_hint = true;
    }
}

bool on_task() { return t_self != nullptr; }

bool in_isr() { return t_isr_depth > 0; }

void* current_task() { return t_self ? t_self : g_loop; }

ApiScope::ApiScope() {
    Task* t = t_self;
    if (t) os::increment(&t->in_api);
    touch_watchdog();
}

ApiScope::~ApiScope() {
    Task* t = t_self;
    if (t) os::decrement(&t->in_api);
    touch_watchdog();
}

static void vlog(int level, const char* format, va_list ap) {
    if (!has_api || !api.log) return;
    char buf[512];
    vsnprintf(buf, sizeof buf, format, ap);
    ApiScope scope;
    api.log(api.user, level, buf);
}

void log(int level, const char* format, ...) {
    va_list ap;
    va_start(ap, format);
    vlog(level, format, ap);
    va_end(ap);
}

void log_once(int key, int level, const char* format, ...) {
    for (int k : g_log_once_keys) if (k == key) return;
    g_log_once_keys.push_back(key);
    va_list ap;
    va_start(ap, format);
    vlog(level, format, ap);
    va_end(ap);
}

void raise_isr(isr_fn fn, void* arg) {
    g_isr_queue.push_back(IsrItem{fn, arg});
    update_sys_due();
}

int schedule_event(uint64_t at, isr_fn fn, void* arg) {
    int id = g_next_event_id++;
    g_timed.push_back(TimedItem{at, id, fn, arg});
    update_sys_due();
    return id;
}

void cancel_event(int id) {
    for (size_t i = 0; i < g_timed.size(); i++) {
        if (g_timed[i].id == id) {
            g_timed.erase(g_timed.begin() + i);
            break;
        }
    }

    update_sys_due();
}

void set_interrupts_enabled(bool enabled) {
    g_irq_enabled = enabled;
    update_sys_due();
}

void* create_task(void (*fn)(void*), const char* name, uint32_t stack, void* arg, int priority) {
    Lock l;
    Task* t = new_task(fn, name, priority, false);
    t->arg = arg;
    t->stack = stack;
    t->wake = g_now;
    if (g_running && !g_running->is_sys && priority > g_running->prio) g_preempt_hint = true;
    return t;
}

void delete_task(void* task) {
    Task* t = static_cast<Task*>(task);
    if (!t || t == t_self) {
        if (t_self && !t_self->is_sys) throw TaskExit();
        return;
    }

    Lock l;
    t->kill = true;
    t->suspended = false;
    t->wait_obj = nullptr;
    t->wake = g_now;
}

void suspend_task(void* task) {
    Task* t = task ? static_cast<Task*>(task) : t_self;
    if (!t || t->is_sys) return;
    Lock l;
    t->suspended = true;
    if (t != t_self) return;
    switch_away(t);
    fed(t);
}

void resume_task(void* task) {
    Task* t = static_cast<Task*>(task);
    if (!t) return;
    Lock l;
    if (!t->suspended) return;
    t->suspended = false;
    if (t->wake < g_now || t->wait_obj == nullptr) t->wake = g_now;
    if (g_running && !g_running->is_sys && t->prio > g_running->prio) g_preempt_hint = true;
}

const char* task_name(void* task) {
    Task* t = task ? static_cast<Task*>(task) : t_self;
    return t ? t->name : "";
}

int task_priority(void* task) {
    Task* t = task ? static_cast<Task*>(task) : t_self;
    return t ? t->prio : 0;
}

void set_task_priority(void* task, int priority) {
    Task* t = task ? static_cast<Task*>(task) : t_self;
    if (!t || t->is_sys) return;
    Lock l;
    t->prio = priority;
    g_preempt_hint = true;
}

bool can_block(uint32_t ticks) { return ticks != 0 && on_task() && !in_isr(); }

int task_state(void* task) {
    const Task* t = static_cast<Task*>(task);
    if (!t || t == t_self) return 0;
    if (t->finished || t->kill) return 4;
    if (t->suspended) return 3;
    return t->wake > g_now ? 2 : 1;
}

int task_count() {
    int n = 0;
    for (const Task* t : g_tasks) if (!t->finished) n++;
    return n + 2;  // + IDLE0/IDLE1
}

void* find_task(const char* name) {
    for (Task* t : g_tasks) if (!t->finished && strcmp(t->name, name) == 0) return t;
    return nullptr;
}

uint32_t* task_notify_value(void* task) {
    Task* t = task ? static_cast<Task*>(task) : t_self;
    return t ? t->notify : nullptr;
}

void block_forever() {
    Task* t = t_self;
    if (!t || t->is_sys) return;
    Lock l;
    t->wake = UINT64_MAX;
    switch_away(t);
}

uint32_t random32() {
    uint64_t x = g_rng;
    x ^= x >> 12;
    x ^= x << 25;
    x ^= x >> 27;
    g_rng = x;
    return (uint32_t)((x * 0x2545F4914F6CDD1Dull) >> 32);
}

void seed_random(uint64_t seed) { g_rng = seed ? seed : 0x9E3779B97F4A7C15ull; }

void* heap_alloc(size_t n) {
    if (!heap()) return (malloc)(n ? n : 1);
    HeapScope scope;
    void* p = g_heap.alloc(n ? n : 1);
    if (p) os::add(&g_heap_bytes, (long long)g_heap.size(p));
    return p;
}

void* heap_realloc(void* p, size_t n) {
    if (!p) return heap_alloc(n);
    if (!heap()) return nullptr;
    HeapScope scope;
    long long before = (long long)g_heap.size(p);
    void* q = g_heap.resize(p, n ? n : 1);
    if (q) os::add(&g_heap_bytes, (long long)g_heap.size(q) - before);
    return q;
}

void heap_free(void* p) {
    if (!p || g_heap_dead || !g_heap_open) return;
    HeapScope scope;
    os::add(&g_heap_bytes, -(long long)g_heap.size(p));
    g_heap.release(p);
}

size_t heap_in_use() { return (size_t)(g_heap_bytes > 0 ? g_heap_bytes : 0); }

/* The stacks of the sketch's own running tasks: xTaskCreate takes them from the heap on the chip. */
size_t task_stack_bytes() {
    Lock l;   // a critical section: taking it again is fine
    size_t n = 0;
    for (const Task* t : g_tasks)
        if (!t->finished && !t->is_sys) n += t->stack;
    return n;
}

}  // namespace rw

/* ======================================================================= C allocation -> the chip's heap
   [mem-budget] The sketch's malloc, calloc, realloc and free (Arduino.h names them so) come from the same private
   heap as new, so what it holds is counted against the chip's heap. Each block carries a tag before it: a pointer
   that did not come from here (strdup and other CRT functions allocate with the CRT) goes back to the CRT. */
namespace {
const uint64_t kBlockTag = 0x52574D454D424C4Bull;   // "RWMEMBLK"
struct BlockHead {
    uint64_t tag;
    uint64_t size;
};

inline BlockHead* head_of(void* p) { return reinterpret_cast<BlockHead*>(static_cast<char*>(p) - sizeof(BlockHead)); }

inline bool ours(void* p) { return p && head_of(p)->tag == kBlockTag; }
}  // namespace

extern "C" void* rw_malloc(size_t n) {
    auto* h = static_cast<BlockHead*>(rw::heap_alloc(n + sizeof(BlockHead)));
    if (!h) return nullptr;
    h->tag = kBlockTag;
    h->size = n;
    return h + 1;
}

extern "C" void* rw_calloc(size_t count, size_t size) {
    if (size && count > (size_t)-1 / size) return nullptr;
    void* p = rw_malloc(count * size);
    if (p) memset(p, 0, count * size);
    return p;
}

extern "C" void rw_free(void* p) {
    if (!p) return;
    if (!ours(p)) {
        (free)(p);
        return;
    }

    BlockHead* h = head_of(p);
    h->tag = 0;
    rw::heap_free(h);
}

extern "C" void* rw_realloc(void* p, size_t n) {
    if (!p) return rw_malloc(n);
    if (!ours(p)) return (realloc)(p, n);
    if (n == 0) {
        rw_free(p);
        return nullptr;
    }

    auto* h = static_cast<BlockHead*>(rw::heap_realloc(head_of(p), n + sizeof(BlockHead)));
    if (!h) return nullptr;
    h->size = n;
    return h + 1;
}

/* ======================================================================= C++ allocation -> private heap
   A watchdog-killed thread may die while holding a heap lock; keeping the sketch's
   allocations in a private heap that disappears with the DLL protects the host. */
void* operator new(size_t n) {
    void* p = rw::heap_alloc(n);
    if (!p) throw std::bad_alloc();
    return p;
}
void* operator new[](size_t n) {
    void* p = rw::heap_alloc(n);
    if (!p) throw std::bad_alloc();
    return p;
}
void* operator new(size_t n, const std::nothrow_t&) noexcept { return rw::heap_alloc(n); }
void* operator new[](size_t n, const std::nothrow_t&) noexcept { return rw::heap_alloc(n); }
void operator delete(void* p) noexcept { rw::heap_free(p); }
void operator delete[](void* p) noexcept { rw::heap_free(p); }
void operator delete(void* p, size_t) noexcept { rw::heap_free(p); }
void operator delete[](void* p, size_t) noexcept { rw::heap_free(p); }
void operator delete(void* p, const std::nothrow_t&) noexcept { rw::heap_free(p); }
void operator delete[](void* p, const std::nothrow_t&) noexcept { rw::heap_free(p); }

/* ======================================================================= exported C ABI */
using namespace rw;

RW_EXPORT int rw_abi_version(void) { return RW_ABI_VERSION; }

RW_EXPORT int rw_init(const rw_host_api* host, const rw_config* cfg) {
    if (!host || host->abi_version != RW_ABI_VERSION || host->struct_size < sizeof(rw_host_api)) return -1;
    if (g_started) return -2;
    sched_init();
    api = *host;
    has_api = true;
    memset(&config, 0, sizeof config);
    if (cfg) memcpy(&config, cfg, cfg->struct_size < sizeof config ? cfg->struct_size : sizeof config);
    config.struct_size = sizeof config;
    if (config.watchdog_ms == 0) config.watchdog_ms = 2000;
    if (!(config.cost_scale > 0.0)) config.cost_scale = 1.0;
    g_now = g_limit = config.time_origin_ns;
    seed_random(config.random_seed);
    g_log_once_keys.clear();
    g_status = RW_STATUS_OK;
    g_status_msg[0] = 0;
    hal_reset();
    return 0;
}

/* [cizim-lif] The tasks as fibers of the thread that calls rw_start() and rw_run_until(): for a process that is the sketch's own
   (managed code may not run on a fiber). Returns whether they are; to be called before rw_start(). */
RW_EXPORT int rw_one_thread(int on) {
#ifdef _WIN32
    if (!g_started) g_one_thread = on != 0;
#else
    (void)on;
#endif
    return g_one_thread ? 1 : 0;
}

RW_EXPORT int rw_start(uint64_t start_ns) {
    if (!has_api || g_started) return -1;
#ifdef _WIN32
    if (g_one_thread) start_watch();
#endif
    Lock l;
    g_stopping = false;
    g_stopping_flag = false;
    g_crashed = false;
    g_hung = false;
    g_sim_wdt = false;
    g_irq_enabled = true;
    g_status = RW_STATUS_OK;
    g_status_msg[0] = 0;
    g_running = nullptr;
    g_host_turn = true;
    if (start_ns < g_now) start_ns = g_now;
    g_sys = new_task(sys_task_main, "sys_evt", 100, true);
    g_sys->wake = UINT64_MAX;
    g_loop = new_task(loop_task_main, "loopTask", 1, false);
    g_loop->wake = start_ns;
#ifdef ROBOTWIN_RP2040
    if (::rw_has_core1()) {
        Task* core1 = new_task(core1_task_main, "core1", 1, false);   // [rp2040] the second Cortex-M0+
        core1->wake = start_ns;
    }
#endif
    update_sys_due();
    g_started = true;
    return 0;
}

int rw_halted_status();

/* [bos-dilim] Until when nothing on the chip has anything to do unless something comes in from outside: a slice that ends before it
   need not be run at all. 0: unknown, run every slice. */
RW_EXPORT uint64_t rw_next_due(void) {
    if (!g_started || g_crashed || g_hung || g_sim_wdt || rw_halted_status() == RW_STATUS_BREAK || !hal_slice_idle()) return 0;
    Lock l;
    update_sys_due();
    uint64_t due = g_sys_due;
    for (const Task* t : g_tasks)
        if (!t->is_sys && eligible(t) && t->wake < due) due = t->wake;
    return due;
}

/* [bos-dilim] The slices the host did not ask for, as if they had been run: the last began at start_ns and ended at limit_ns. */
RW_EXPORT void rw_skipped(uint64_t start_ns, uint64_t limit_ns) {
    if (!g_started || limit_ns <= g_limit) return;
    Lock l;
    if (g_now < start_ns) g_now = start_ns;
    g_limit = limit_ns;
}

RW_EXPORT int rw_run_until(uint64_t time_ns) {
    if (!g_started) return RW_STATUS_NOT_RUNNING;
    if (g_crashed) return RW_STATUS_CRASHED;
    if (g_hung) return RW_STATUS_WATCHDOG;
    if (rw_halted_status() == RW_STATUS_BREAK) return RW_STATUS_BREAK;   // [d8-7] stopped at a breakpoint
    Lock l;
    if (time_ns <= g_limit) return RW_STATUS_OK;
    uint64_t slice_start = g_limit;
    rw::hal_pcnt_settle(slice_start);   // [pcnt-filter] edges that have outlasted the glitch filter by now
    g_limit = time_ns;
    if (g_now < slice_start) g_now = slice_start;  // the CPU idled until the start of this slice
#ifdef ROBOTWIN_RP2040
    rw::hal_pio_slice(slice_start);   // [pio] the state machines that run behind catch up with the circuit
#endif
    hal_slice_start();
    Task* next = pick_next();
    if (!next) {
#ifdef ROBOTWIN_RP2040
        rw::hal_pio_slice_end(time_ns);
#endif
        return RW_STATUS_OK;
    }

    g_host_turn = false;
    touch_watchdog();
    hand_to(next);
#ifdef _WIN32
    if (g_one_thread && !run_fibers()) {
        rtc_save();   // [yuk-bekcisi] RTC_NOINIT_ATTR variables outlive the watchdog's reset too
        return RW_STATUS_WATCHDOG;
    }
#endif
    while (!g_host_turn) {
        g_host_cv.wait_ms(g_cs, 50);
        if (g_host_turn) break;
        if (overdue()) {
            report_hung();
            rtc_save();
            return RW_STATUS_WATCHDOG;
        }
    }

    if (g_crashed) {
        rtc_save();   // [uyku-bellegi] RTC_NOINIT_ATTR variables outlive the crash
        return RW_STATUS_CRASHED;
    }
    if (g_sim_wdt) {
        rtc_save();
        // [h-esp32-hesap-zamani] a task computed for watchdog_ms of simulated time without an Arduino call
        unsigned long ms = (unsigned long)(uptime_ns() / 1000000ull);
        report(RW_STATUS_WATCHDOG,
               "E (%lu) task_wdt: Task watchdog got triggered. The following tasks did not reset the watchdog in time:\r\n"
               "E (%lu) task_wdt:  - %s (CPU 1)\r\n"
               "E (%lu) task_wdt: Tasks currently running:\r\n"
               "E (%lu) task_wdt: CPU 0: IDLE\r\n"
               "E (%lu) task_wdt: CPU 1: %s\r\n"
               "(simulator: %s computed for %u ms of simulated time without calling the Arduino API)",
               ms, ms, g_sim_wdt_name, ms, ms, ms, g_sim_wdt_name, g_sim_wdt_name, config.watchdog_ms);
        return RW_STATUS_WATCHDOG;
    }
    if (rw_halted_status() == RW_STATUS_BREAK) return RW_STATUS_BREAK;   // [d8-7] a task stopped at a breakpoint inside the slice
#ifdef ROBOTWIN_RP2040
    rw::hal_pio_slice_end(time_ns);   // [pio] the in-step state machines run to the slice's end, their edges go out
#endif
    return RW_STATUS_OK;
}

RW_EXPORT void rw_stop(void) {
    if (!g_started) return;
    Task* hung = g_hung ? g_running : nullptr;
    {
        Lock l;
        g_stopping = true;
        g_stopping_flag = true;
        for (Task* t : g_tasks) t->cv.wake();
    }

#ifdef _WIN32
    if (g_one_thread) {
        // each task leaves its stack by itself (AbortSketch); one that hangs as it does, or did before, is left behind
        for (size_t i = 0; i < g_tasks.size(); i++) {
            Task* t = g_tasks[i];
            if (t == hung || t->finished || !t->fiber.f) continue;
            touch_watchdog();
            g_running = t;
            g_host_turn = false;
            while (!g_host_turn) pass_on(nullptr);
        }

        end_watch();
        for (Task* t : g_tasks) t->fiber.close();
    }
#endif

    for (Task* t : g_tasks) {
        if (t == hung || !t->thread.valid()) continue;
        if (!t->thread.join(3000)) t->thread.kill(&t->in_api);
    }

    if (hung && hung->thread.valid()) hung->thread.kill(&hung->in_api);

    Lock l;
    for (Task* t : g_tasks) {
        t->thread.close();
        delete t;
    }

    g_tasks.clear();
    g_sys = nullptr;
    g_loop = nullptr;
    g_running = nullptr;
    g_host_turn = true;
    g_isr_queue.clear();
    g_timed.clear();
    g_irq_enabled = true;
    update_sys_due();
    g_started = false;
    g_stopping = false;
    g_stopping_flag = false;
    g_hung = false;
    g_crashed = false;
    g_sim_wdt = false;
}

RW_EXPORT void rw_pin_changed(int gpio, int level, uint64_t time_ns) {
    if (!has_api) return;
    hal_pin_changed(gpio, level, time_ns);
}

RW_EXPORT int rw_serial_rx(int port, const uint8_t* data, int length) {
    if (!has_api || !data || length <= 0) return 0;
    return serial_rx_push(port, data, length);
}

RW_EXPORT uint64_t rw_now_ns(void) { return g_now; }

/* ---------------------------------------------------------------- [d8-7] breakpoints
   The sketch's lines call rw_line(file * 100000 + line) as they start. With no breakpoint and no step asked for it returns
   at once. A task (not an interrupt handler) reaching a breakpoint's line, or any line after a step was asked for, gives
   the baton to the host and waits: the slice ends at that instant, rw_run_until() answers RW_STATUS_BREAK until
   rw_resume(), and nothing else on the chip runs meanwhile (one CPU, one baton). */
static std::vector<int> g_breaks;
static volatile bool g_break_any = false;
static bool g_step = false;
static bool g_halted = false;
static int g_break_where = 0;

/* [h-esp32-hesap-zamani] What the sketch's own code costs the chip, said by its lines (SketchCost at build time): kept on the
   task and charged with its next Arduino call, or once it reaches 10 µs of the chip's time on its own (a loop that calls
   nothing still moves the clock, lets the other tasks and the interrupts run, and can be preempted). */
static const uint64_t kChargeEveryCycles = 2400;
RW_THREAD_LOCAL uint32_t rw_pending_cycles = 0;   // where the sketch's lines add their cycles (Arduino.h's RW_COST)

void rw_line(int where);   // C++: see Arduino.h (a stop leaves by an exception)

/* A task that only computes, calling nothing of the Arduino API for watchdog_ms of simulated time, has hung: the chip's task
   watchdog fires (the host's run ends with RW_STATUS_WATCHDOG and the board reboots, as it did when such a loop froze the
   host's clock). */

void rw_cost(uint32_t cycles) {
    Task* t = t_self;
    if (!t) return;
    t->pending_cycles += cycles + rw_pending_cycles;
    rw_pending_cycles = 0;
    if (t->pending_cycles < kChargeEveryCycles) return;
    advance(0);
    if (t->is_sys || g_sim_wdt || g_now - t->api_at <= (uint64_t)config.watchdog_ms * 1000000ull) return;
    Lock l;
    g_sim_wdt = true;
    strncpy_s(g_sim_wdt_name, sizeof g_sim_wdt_name, t->name, _TRUNCATE);
    g_limit = g_now;          // the slice ends here: the host reports the watchdog
    t->wake = g_now;
    g_running = nullptr;
    g_host_turn = true;
    g_host_cv.wake();
    t->in_api++;
    wait_turn(t);
    t->in_api--;
}


void rw_line(int where) {
    if (!g_break_any) return;
    Task* t = t_self;
    if (!t || t->is_sys || t_isr_depth > 0) return;
    Lock l;
    bool hit = g_step;
    for (size_t i = 0; !hit && i < g_breaks.size(); i++) hit = g_breaks[i] == where;
    if (!hit || g_stopping) return;
    g_step = false;
    g_break_any = !g_breaks.empty();
    g_break_where = where;
    g_halted = true;
    g_limit = g_now;          // the slice ends here: the host's clock stops at this instant
    t->wake = g_now;          // ready again the moment the chip is resumed
    g_running = nullptr;
    g_host_turn = true;
    g_host_cv.wake();
    t->in_api++;
    wait_turn(t);
    t->in_api--;
}

RW_EXPORT void rw_set_breakpoints(const int* where, int count) {
    Lock l;
    g_breaks.assign(where, where + (count > 0 && where ? count : 0));
    g_break_any = !g_breaks.empty() || g_step;
}

/* Stops at the next line any task reaches (a step), once the chip runs again. */
RW_EXPORT void rw_break_next(void) {
    Lock l;
    g_step = true;
    g_break_any = true;
}

RW_EXPORT int rw_break_where(void) { return g_halted ? g_break_where : 0; }

RW_EXPORT void rw_resume(void) {
    Lock l;
    g_halted = false;
}

int rw_halted_status() { return g_halted ? RW_STATUS_BREAK : RW_STATUS_OK; }

RW_EXPORT int rw_status_message(char* buffer, int capacity) {
    if (!buffer || capacity <= 0) return (int)strlen(g_status_msg);
    strncpy_s(buffer, (size_t)capacity, g_status_msg, _TRUNCATE);
    return (int)strlen(buffer);
}

/* [mem-budget] What the sketch holds of the chip's memory: heap allocations and its tasks' stacks (bytes). */
RW_EXPORT void rw_memory(uint64_t* heap, uint64_t* stacks) {
    if (heap) *heap = (uint64_t)rw::heap_in_use();
    if (stacks) *stacks = (uint64_t)rw::task_stack_bytes();
}

RW_EXPORT int rw_task_count(void) {
    int n = 0;
    for (const Task* t : g_tasks) if (!t->finished) n++;
    return n;
}
