/* [pio] The RP2040's PIO: two blocks of four state machines run cycle by cycle (the RP2040 datasheet's chapter 3) at
   clk_sys / their divider, on simulated time. Their pins reach the circuit as edges at their own times (op 0x68).

   Time: a state machine that drives pins runs in step with the sketch (synced to the sketch's time at every PIO call and
   to the end of every slice), so its edges and its FIFOs are exact; it sees an input at its last known level (as the
   sketch's digitalRead does). One that only reads pins (a UART receiver, an encoder) runs a slice behind, at the start of
   each slice up to the circuit's time, so it sees every input edge at its own time; what it pushes is there for the
   sketch from that slice on. A handshake of both within less than a slice (an SPI master reading its MISO at MHz) sees
   its inputs a slice late. */
#ifdef ROBOTWIN_RP2040
#include "Arduino.h"
#include "rw_internal.h"
#include "hardware/pio.h"
#include <string.h>
#include <vector>

pio_hw_t rw_pio_hw[NUM_PIOS];

namespace {
using namespace rw;

constexpr int kSms = NUM_PIO_STATE_MACHINES;
constexpr int kGpios = 30;
constexpr int kPioPins = 0x68;   /* in: n × { i32 gpio, i32 state, i64 time_ns } (the host's Esp32RadioOp.PioPins) */
constexpr int kClaim = 8, kRelease = 9;

struct Fifo {
    uint32_t v[8];
    uint64_t at[8];   /* when an entry is there for the state machine (a TX push, in 1/256 clocks) */
    int head = 0, count = 0;
    void clear() { head = count = 0; }
};

struct Sm {
    uint32_t clkdiv = 1u << 16, execctrl = 31u << 12, shiftctrl = (1u << 18) | (1u << 19), pinctrl = 5u << 26;
    uint8_t pc = 0;
    uint32_t x = 0, y = 0, isr = 0, osr = 0;
    int isr_count = 0, osr_count = 32;
    bool enabled = false, claimed = false;
    uint64_t next = 0;        /* its next cycle, in 1/256 system clocks */
    uint16_t cur = 0;         /* the instruction it runs next (fetched, or from an EXEC) */
    bool have_cur = false, from_exec = false;
    bool stalled = false, side_done = false, irq_set_done = false, push_pending = false;
    bool lag = false;         /* reads pins and drives none: runs a slice behind, with exact inputs */
    bool parked = false;      /* stalled on what only the sketch, another SM or a new slice changes */
    Fifo tx, rx;
};

struct Block {
    uint16_t mem[PIO_INSTRUCTION_COUNT] = {};
    uint32_t used = 0;
    struct Loaded { int offset, length; };
    std::vector<Loaded> programs;
    Sm sm[kSms];
    uint32_t irq = 0;
    uint32_t pad_out = 0, pad_oe = 0;
    uint32_t inte[2] = {0, 0}, intf[2] = {0, 0};
    uint32_t fdebug = 0;
    uint64_t now = 0;         /* the in-step state machines have run up to (1/256 clocks) */
};

Block g_b[NUM_PIOS];
double g_sys_hz = 133e6;
uint8_t g_func[32];
uint8_t g_pull[32];           /* 0 none, 1 up, 2 down (the pad's reset: down) */
uint8_t g_sent[32];           /* the state last sent to the host (0xFF: none) */
struct Rec { int32_t gpio; int32_t state; int64_t time; };
std::vector<Rec> g_out;
struct InEdge { uint64_t ns; uint8_t level; };
std::vector<InEdge> g_in[32];
uint8_t g_in_base[32];
uint64_t g_slice_ns = 0;      /* the circuit's time at this slice's start */
irq_handler_t g_handler[4][4];
bool g_irq_on[4];
bool g_irq_pending[4];
int g_tick = 0;
bool g_running = false;       /* inside the stepping loop: a PIO call from a handler does not step again */

inline uint64_t to_clk(uint64_t ns) { return (uint64_t)((double)ns * g_sys_hz / 1e9 * 256.0); }
inline uint64_t to_ns(uint64_t clk) { return (uint64_t)((double)(clk >> 8) * 1e9 / g_sys_hz + 0.5); }
inline uint64_t period(const Sm& s) {
    uint32_t i = s.clkdiv >> 16, f = (s.clkdiv >> 8) & 0xFFu;
    return i == 0 ? 65536ull * 256ull : (uint64_t)i * 256ull + f;
}
inline int fifo_cap(const Sm& s, bool tx) {
    bool jtx = (s.shiftctrl >> 30) & 1u, jrx = (s.shiftctrl >> 31) & 1u;
    if (tx) return jtx ? 8 : jrx ? 0 : 4;
    return jrx ? 8 : jtx ? 0 : 4;
}
inline int push_thresh(const Sm& s) { int t = (s.shiftctrl >> 20) & 31; return t ? t : 32; }
inline int pull_thresh(const Sm& s) { int t = (s.shiftctrl >> 25) & 31; return t ? t : 32; }
inline bool autopush(const Sm& s) { return (s.shiftctrl >> 16) & 1u; }
inline bool autopull(const Sm& s) { return (s.shiftctrl >> 17) & 1u; }
inline uint32_t rotr(uint32_t v, int n) { n &= 31; return n ? (v >> n) | (v << (32 - n)) : v; }
inline uint32_t bitrev(uint32_t v) { uint32_t r = 0; for (int i = 0; i < 32; i++) { r = (r << 1) | (v & 1u); v >>= 1; } return r; }

int pull_state(int g) { return g_pull[g] == 1 ? 3 : g_pull[g] == 2 ? 4 : 2; }

/* the level the pad takes now: what a PIO drives on it, the sketch's own output, else its input */
int input_level(int g, uint64_t ns, bool lag) {
    if (lag) {
        const auto& e = g_in[g];
        for (size_t i = e.size(); i-- > 0;)
            if (e[i].ns <= ns) return e[i].level;
        return g_in_base[g];
    }
    int l = hal_pin_level(g);
    return l < 0 ? (g_pull[g] == 1 ? 1 : 0) : l;
}

int pad_level(int g, uint64_t clk, bool lag) {
    if (g < 0 || g >= kGpios) return 0;
    int f = g_func[g];
    if (f == GPIO_FUNC_PIO0 || f == GPIO_FUNC_PIO1) {
        const Block& b = g_b[f - GPIO_FUNC_PIO0];
        if ((b.pad_oe >> g) & 1u) return (b.pad_out >> g) & 1u;
    } else {
        int d = hal_pin_out_level(g);
        if (d >= 0) return d;
    }

    return input_level(g, to_ns(clk), lag);
}

uint32_t read_pins(uint64_t clk, bool lag) {
    uint32_t v = 0;
    for (int g = 0; g < kGpios; g++) v |= (uint32_t)pad_level(g, clk, lag) << g;
    return v;
}

void flush() {
    if (g_out.empty()) return;
    radio(kPioPins, g_out.data(), (int)(g_out.size() * sizeof(Rec)), nullptr, 0);
    g_out.clear();
}

void emit(int g, int state, uint64_t ns) {
    g_out.push_back(Rec{g, state, (int64_t)ns});
    if (g_out.size() >= 4096) flush();
}

/* the pads of block bi changed at clk: the edges of the pins whose function is this PIO */
void pads_changed(int bi, uint64_t clk) {
    const Block& b = g_b[bi];
    uint64_t ns = to_ns(clk);
    for (int g = 0; g < kGpios; g++) {
        if (g_func[g] != GPIO_FUNC_PIO0 + bi) continue;
        int st = ((b.pad_oe >> g) & 1u) ? (int)((b.pad_out >> g) & 1u) : pull_state(g);
        if (g_sent[g] == st) continue;
        g_sent[g] = (uint8_t)st;
        emit(g, st, ns);
    }
}

void unpark_all(Block& b, uint64_t clk) {
    for (Sm& s : b.sm) {
        if (!s.parked) continue;
        s.parked = false;
        if (s.next < clk) {
            uint64_t p = period(s);
            s.next += (clk - s.next + p - 1) / p * p;
        }
    }
}

void write_pins(int bi, int base, int count, uint32_t value, bool dirs, uint64_t clk) {
    Block& b = g_b[bi];
    uint32_t& reg = dirs ? b.pad_oe : b.pad_out;
    uint32_t before = reg;
    for (int i = 0; i < count; i++) {
        int g = (base + i) & 31;
        if ((value >> i) & 1u) reg |= 1u << g;
        else reg &= ~(1u << g);
    }

    if (reg == before) return;
    pads_changed(bi, clk);
    unpark_all(b, clk);   /* a state machine waiting on a pin may see it now */
}

bool fifo_push(Fifo& f, int cap, uint32_t v, uint64_t at) {
    if (f.count >= cap) return false;
    int i = (f.head + f.count) % 8;
    f.v[i] = v;
    f.at[i] = at;
    f.count++;
    return true;
}

/* an entry there for the state machine at clk (a TX push the sketch made later is not, for one that runs behind) */
bool fifo_ready(const Fifo& f, uint64_t clk) { return f.count > 0 && f.at[f.head] <= clk; }

uint32_t fifo_pop(Fifo& f) {
    uint32_t v = f.v[f.head];
    f.head = (f.head + 1) % 8;
    f.count--;
    return v;
}

int irq_index(int idx, int sm) { return (idx & 0x10) ? ((idx & 4) | ((idx + sm) & 3)) : (idx & 7); }

enum Outcome { Done, Stall, Jump, Exec };
struct Result { Outcome o; int pc; uint16_t ins; int wait_pin; };

Result execute(int bi, int smi, Sm& s, uint16_t ins, uint64_t clk) {
    Block& b = g_b[bi];
    Result r{Done, 0, 0, -1};
    int in_base = (s.pinctrl >> 15) & 31;
    switch (ins >> 13) {
    case 0: {   // JMP
        int cond = (ins >> 5) & 7, addr = ins & 31;
        bool take = false;
        switch (cond) {
        case 0: take = true; break;
        case 1: take = s.x == 0; break;
        case 2: take = s.x != 0; s.x--; break;
        case 3: take = s.y == 0; break;
        case 4: take = s.y != 0; s.y--; break;
        case 5: take = s.x != s.y; break;
        case 6: take = pad_level((s.execctrl >> 24) & 31, clk, s.lag) != 0; break;
        case 7: take = s.osr_count < pull_thresh(s); break;
        }
        if (take) { r.o = Jump; r.pc = addr; }
        return r;
    }
    case 1: {   // WAIT
        int pol = (ins >> 7) & 1, src = (ins >> 5) & 3, idx = ins & 31;
        if (src == 2) {
            int n = irq_index(idx, smi);
            bool f = (b.irq >> n) & 1u;
            if (pol) {
                if (!f) { r.o = Stall; return r; }
                b.irq &= ~(1u << n);
                unpark_all(b, clk);
                return r;
            }

            if (f) r.o = Stall;
            return r;
        }

        int g = src == 0 ? idx : ((in_base + idx) & 31);
        if (pad_level(g, clk, s.lag) != pol) { r.o = Stall; r.wait_pin = g; }
        return r;
    }
    case 2: {   // IN
        if (s.push_pending) {
            if (!fifo_push(s.rx, fifo_cap(s, false), s.isr, clk)) { r.o = Stall; return r; }
            s.push_pending = false;
            s.isr = 0;
            s.isr_count = 0;
            return r;
        }

        int src = (ins >> 5) & 7, n = ins & 31;
        if (!n) n = 32;
        uint32_t data = 0;
        switch (src) {
        case 0: data = rotr(read_pins(clk, s.lag), in_base); break;
        case 1: data = s.x; break;
        case 2: data = s.y; break;
        case 6: data = s.isr; break;
        case 7: data = s.osr; break;
        default: data = 0; break;
        }
        if (n < 32) data &= (1u << n) - 1u;
        if ((s.shiftctrl >> 18) & 1u) s.isr = n == 32 ? data : (s.isr >> n) | (data << (32 - n));
        else s.isr = n == 32 ? data : (s.isr << n) | data;
        s.isr_count = s.isr_count + n > 32 ? 32 : s.isr_count + n;
        if (autopush(s) && s.isr_count >= push_thresh(s)) {
            if (!fifo_push(s.rx, fifo_cap(s, false), s.isr, clk)) {
                s.push_pending = true;   /* the shift is done; it stalls on the push */
                b.fdebug |= 1u << smi;
                r.o = Stall;
                return r;
            }

            s.isr = 0;
            s.isr_count = 0;
        }

        return r;
    }
    case 3: {   // OUT
        int dst = (ins >> 5) & 7, n = ins & 31;
        if (!n) n = 32;
        if (autopull(s) && s.osr_count >= pull_thresh(s)) {
            if (!fifo_ready(s.tx, clk)) {
                b.fdebug |= 1u << (24 + smi);
                r.o = Stall;
                return r;
            }

            s.osr = fifo_pop(s.tx);
            s.osr_count = 0;
        }

        uint32_t data;
        if ((s.shiftctrl >> 19) & 1u) {
            data = n == 32 ? s.osr : s.osr & ((1u << n) - 1u);
            s.osr = n == 32 ? 0 : s.osr >> n;
        } else {
            data = n == 32 ? s.osr : s.osr >> (32 - n);
            s.osr = n == 32 ? 0 : s.osr << n;
        }

        s.osr_count = s.osr_count + n > 32 ? 32 : s.osr_count + n;
        int out_base = s.pinctrl & 31, out_count = (s.pinctrl >> 20) & 63;
        switch (dst) {
        case 0: write_pins(bi, out_base, out_count, data, false, clk); break;
        case 1: s.x = data; break;
        case 2: s.y = data; break;
        case 4: write_pins(bi, out_base, out_count, data, true, clk); break;
        case 5: r.o = Jump; r.pc = data & 31; break;
        case 6: s.isr = data; s.isr_count = n; break;
        case 7: r.o = Exec; r.ins = (uint16_t)data; break;
        default: break;
        }
        return r;
    }
    case 4: {   // PUSH / PULL
        bool pull = (ins >> 7) & 1, ifx = (ins >> 6) & 1, blk = (ins >> 5) & 1;
        if (!pull) {
            if (ifx && s.isr_count < push_thresh(s)) return r;
            if (!fifo_push(s.rx, fifo_cap(s, false), s.isr, clk)) {
                b.fdebug |= 1u << smi;
                if (blk) { r.o = Stall; return r; }
            }

            s.isr = 0;
            s.isr_count = 0;
            return r;
        }

        if (ifx && s.osr_count < pull_thresh(s)) return r;
        if (autopull(s) && s.osr_count < pull_thresh(s)) return r;   /* with autopull a PULL of a full OSR does nothing */
        if (!fifo_ready(s.tx, clk)) {
            b.fdebug |= 1u << (24 + smi);
            if (blk) { r.o = Stall; return r; }
            s.osr = s.x;   /* a non-blocking PULL of an empty FIFO: MOV OSR, X */
            s.osr_count = 0;
            return r;
        }

        s.osr = fifo_pop(s.tx);
        s.osr_count = 0;
        return r;
    }
    case 5: {   // MOV
        int dst = (ins >> 5) & 7, op = (ins >> 3) & 3, src = ins & 7;
        uint32_t v = 0;
        switch (src) {
        case 0: v = rotr(read_pins(clk, s.lag), in_base); break;
        case 1: v = s.x; break;
        case 2: v = s.y; break;
        case 5: {
            int n = s.execctrl & 15;
            int level = (s.execctrl >> 4) & 1u ? s.rx.count : s.tx.count;
            v = level < n ? 0xFFFFFFFFu : 0u;
            break;
        }
        case 6: v = s.isr; break;
        case 7: v = s.osr; break;
        default: v = 0; break;
        }
        if (op == 1) v = ~v;
        else if (op == 2) v = bitrev(v);
        switch (dst) {
        case 0: write_pins(bi, s.pinctrl & 31, (s.pinctrl >> 20) & 63, v, false, clk); break;
        case 1: s.x = v; break;
        case 2: s.y = v; break;
        case 4: r.o = Exec; r.ins = (uint16_t)v; break;
        case 5: r.o = Jump; r.pc = v & 31; break;
        case 6: s.isr = v; s.isr_count = 0; break;
        case 7: s.osr = v; s.osr_count = 0; break;
        default: break;
        }
        return r;
    }
    case 6: {   // IRQ
        bool clr = (ins >> 6) & 1, wait = (ins >> 5) & 1;
        int n = irq_index(ins & 31, smi);
        if (clr) {
            b.irq &= ~(1u << n);
            unpark_all(b, clk);
            return r;
        }

        if (!s.irq_set_done) {
            b.irq |= 1u << n;
            s.irq_set_done = true;
            unpark_all(b, clk);
        }

        if (wait && ((b.irq >> n) & 1u)) r.o = Stall;
        return r;
    }
    default: {   // SET
        int dst = (ins >> 5) & 7, v = ins & 31;
        int base = (s.pinctrl >> 5) & 31, count = (s.pinctrl >> 26) & 7;
        switch (dst) {
        case 0: write_pins(bi, base, count, (uint32_t)v, false, clk); break;
        case 1: s.x = (uint32_t)v; break;
        case 2: s.y = (uint32_t)v; break;
        case 4: write_pins(bi, base, count, (uint32_t)v, true, clk); break;
        default: break;
        }
        return r;
    }
    }
}

/* the side-set of an instruction: on its first cycle, stalled or not */
void side_set(int bi, Sm& s, uint16_t ins, uint64_t clk) {
    int sscount = (s.pinctrl >> 29) & 7;
    if (sscount == 0) return;
    bool opt = (s.execctrl >> 30) & 1u;
    int dbits = 5 - sscount, field = (ins >> 8) & 0x1F;
    int bits = sscount - (opt ? 1 : 0);
    if (opt && !(field & 0x10)) return;
    uint32_t val = (uint32_t)(field >> dbits) & ((1u << bits) - 1u);
    write_pins(bi, (s.pinctrl >> 10) & 31, bits, val, (s.execctrl >> 29) & 1u, clk);
}

int delay_of(const Sm& s, uint16_t ins) {
    int dbits = 5 - ((s.pinctrl >> 29) & 7);
    return ((ins >> 8) & 0x1F) & ((1 << dbits) - 1);
}

/* one cycle of state machine smi at s.next */
void step(int bi, int smi, Sm& s) {
    Block& b = g_b[bi];
    uint64_t clk = s.next, p = period(s);
    if (!s.have_cur) {
        s.cur = b.mem[s.pc];
        s.have_cur = true;
        s.from_exec = false;
    }

    uint16_t ins = s.cur;
    Result r = execute(bi, smi, s, ins, clk);
    if (!s.side_done) {
        side_set(bi, s, ins, clk);   /* after the instruction's own pins: side-set wins on a pin both write */
        s.side_done = true;
    }

    if (r.o == Stall) {
        s.stalled = true;
        // what can end the stall: a pin's next known edge (behind), else the sketch, another state machine or a new slice
        if (s.lag && r.wait_pin >= 0) {
            const auto& e = g_in[r.wait_pin];
            uint64_t ns = to_ns(clk);
            for (const auto& x : e) {
                if (x.ns > ns) {
                    uint64_t at = to_clk(x.ns);
                    s.next += at > clk ? (at - clk + p - 1) / p * p : p;
                    return;
                }
            }
        }

        if (s.lag && s.tx.count > 0 && s.tx.at[s.tx.head] > clk) {
            uint64_t at = s.tx.at[s.tx.head];
            s.next += (at - clk + p - 1) / p * p;
            return;
        }

        s.parked = true;
        s.next += p;
        return;
    }

    s.stalled = false;
    s.side_done = false;
    s.irq_set_done = false;
    bool was_exec = s.from_exec;
    s.have_cur = false;
    int delay = delay_of(s, ins);
    if (r.o == Exec) {
        s.cur = r.ins;
        s.have_cur = true;
        s.from_exec = true;
        delay = 0;
    }

    if (r.o == Jump) s.pc = (uint8_t)r.pc;
    else if (!was_exec) {
        int top = (s.execctrl >> 12) & 31, bottom = (s.execctrl >> 7) & 31;
        s.pc = (uint8_t)(s.pc == top ? bottom : (s.pc + 1) & 31);
    }

    s.next += p * (uint64_t)(1 + delay);
}

/* runs the state machines of one kind (behind or in step) of block bi up to clk */
void run(int bi, bool lag, uint64_t target) {
    Block& b = g_b[bi];
    g_running = true;
    for (;;) {
        int best = -1;
        for (int i = 0; i < kSms; i++) {
            const Sm& s = b.sm[i];
            if (!s.enabled || s.lag != lag || s.parked || s.next > target) continue;
            if (best < 0 || s.next < b.sm[best].next) best = i;
        }

        if (best < 0) break;
        step(bi, best, b.sm[best]);
    }

    for (Sm& s : b.sm) {
        if (!s.enabled || s.lag != lag || s.next > target) continue;
        uint64_t p = period(s);
        s.next += (target - s.next) / p * p + p;   /* a parked one keeps its phase */
    }

    g_running = false;
}

uint32_t intr(const Block& b) {
    uint32_t r = 0;
    for (int i = 0; i < kSms; i++) {
        const Sm& s = b.sm[i];
        if (s.rx.count > 0) r |= 1u << i;
        if (s.tx.count < fifo_cap(s, true)) r |= 1u << (4 + i);
    }
    return r | ((b.irq & 0xFu) << 8);
}

void run_handlers(void* arg) {
    int line = (int)(intptr_t)arg;
    for (irq_handler_t h : g_handler[line])
        if (h) h();
    g_irq_pending[line] = false;
}

void check_irqs() {
    for (int line = 0; line < 4; line++) {
        const Block& b = g_b[line / 2];
        uint32_t ints = (intr(b) | b.intf[line & 1]) & b.inte[line & 1];
        if (!ints || !g_irq_on[line] || g_irq_pending[line]) continue;
        bool any = false;
        for (irq_handler_t h : g_handler[line]) any |= h != nullptr;
        if (!any) continue;
        g_irq_pending[line] = true;
        raise_isr(run_handlers, (void*)(intptr_t)line);
    }
}

void sync_to(uint64_t ns) {
    if (g_running) return;
    uint64_t clk = to_clk(ns);
    for (int bi = 0; bi < NUM_PIOS; bi++) {
        Block& b = g_b[bi];
        if (clk <= b.now) continue;
        run(bi, false, clk);
        b.now = clk;
    }

    check_irqs();
}

void sync() { sync_to(now_ns()); }

/* an interrupt line enabled: the in-step state machines are looked at every 10 µs, so their interrupts come on time */
void tick(void*) {
    g_tick = 0;
    sync();
    bool want = false;
    for (int line = 0; line < 4; line++) want |= g_irq_on[line] && g_b[line / 2].inte[line & 1] != 0;
    if (want) g_tick = schedule_event(now_ns() + 10000, tick, nullptr);
}

void want_tick() {
    if (g_tick) return;
    for (int line = 0; line < 4; line++) {
        if (g_irq_on[line] && g_b[line / 2].inte[line & 1] != 0) {
            g_tick = schedule_event(now_ns() + 10000, tick, nullptr);
            return;
        }
    }
}

Block& blk(PIO pio) { return g_b[pio_get_index(pio) & 1]; }
Sm& smr(PIO pio, uint sm) { return blk(pio).sm[sm & 3]; }

/* the state machine reads pins and drives none (its pins set up before it runs): it can run behind */
bool reads_only(const Block& b, const Sm& s) {
    int from = 0, to = PIO_INSTRUCTION_COUNT - 1;
    for (const auto& p : b.programs) {
        if (s.pc >= p.offset && s.pc < p.offset + p.length) {
            from = p.offset;
            to = p.offset + p.length - 1;
            break;
        }
    }

    bool reads = false, drives = false;
    int sscount = (s.pinctrl >> 29) & 7;
    bool opt = (s.execctrl >> 30) & 1u;
    if (sscount > (opt ? 1 : 0)) {
        if (!opt) drives = true;
        else
            for (int i = from; i <= to; i++) drives |= ((b.mem[i] >> 12) & 1u) != 0;
    }

    for (int i = from; i <= to; i++) {
        uint16_t ins = b.mem[i];
        int op = ins >> 13, a = (ins >> 5) & 7;
        if (op == 0 && a == 6) reads = true;                                   // JMP PIN
        if (op == 1 && ((ins >> 5) & 3) < 2) reads = true;                    // WAIT GPIO / PIN
        if (op == 2 && a == 0) reads = true;                                   // IN PINS
        if (op == 5 && (ins & 7) == 0) reads = true;                           // MOV x, PINS
        if (op == 3 && (a == 0 || a == 4 || a == 7)) drives = true;           // OUT PINS / PINDIRS / EXEC
        if (op == 7 && (a == 0 || a == 4)) drives = true;                      // SET PINS / PINDIRS
        if (op == 5 && (a == 0 || a == 4)) drives = true;                      // MOV PINS / EXEC
    }

    return reads && !drives;
}

void restart(Sm& s) {
    s.isr = 0;
    s.isr_count = 0;
    s.osr_count = 32;
    s.stalled = s.side_done = s.irq_set_done = s.push_pending = false;
    s.have_cur = false;
    s.parked = false;
}

void exec_now(int bi, int smi, uint16_t ins) {
    Sm& s = g_b[bi].sm[smi];
    uint64_t clk = to_clk(now_ns());
    Result r = execute(bi, smi, s, ins, clk);
    side_set(bi, s, ins, clk);
    if (r.o == Stall) {
        s.cur = ins;
        s.have_cur = true;
        s.from_exec = true;
        s.stalled = true;
        s.side_done = true;
        return;
    }

    s.stalled = false;
    if (r.o == Jump) {
        s.pc = (uint8_t)r.pc;
        s.have_cur = false;
    } else if (r.o == Exec) {
        s.cur = r.ins;
        s.have_cur = true;
        s.from_exec = true;
    }
}

int load(PIO pio, const pio_program_t* program, int offset) {
    Block& b = blk(pio);
    for (int i = 0; i < program->length; i++) {
        uint16_t ins = program->instructions[i];
        if ((ins & 0xE000u) == 0) ins = (uint16_t)(ins + offset);   /* a JMP's address moves with the program */
        b.mem[offset + i] = ins;
    }

    b.used |= (program->length >= 32 ? 0xFFFFFFFFu : ((1u << program->length) - 1u)) << offset;
    b.programs.push_back({offset, program->length});
    return offset;
}

int find_offset(PIO pio, const pio_program_t* program) {
    const Block& b = blk(pio);
    if (program->length > PIO_INSTRUCTION_COUNT || program->length == 0) return -1;
    uint32_t mask = program->length >= 32 ? 0xFFFFFFFFu : (1u << program->length) - 1u;
    if (program->origin >= 0) {
        int o = program->origin;
        return o + program->length <= 32 && !(b.used & (mask << o)) ? o : -1;
    }

    for (int o = 32 - program->length; o >= 0; o--)   /* the SDK fills from the top */
        if (!(b.used & (mask << o))) return o;
    return -1;
}

void need_sm(PIO pio, uint sm) {
    if (sm >= kSms) log_once(0x900, RW_LOG_ERROR, "PIO: state machine %u does not exist (0-3)", sm);
}

}  // namespace

namespace rw {

/* every chip reset */
void hal_pio_reset() {
    for (auto& b : g_b) b = Block();
    memset(rw_pio_hw, 0, sizeof rw_pio_hw);
    for (int g = 0; g < 32; g++) {
        g_func[g] = GPIO_FUNC_NULL;
        g_pull[g] = 2;
        g_sent[g] = 0xFF;
        g_in[g].clear();
        g_in_base[g] = 0;
    }

    g_out.clear();
    memset(g_handler, 0, sizeof g_handler);
    memset(g_irq_on, 0, sizeof g_irq_on);
    memset(g_irq_pending, 0, sizeof g_irq_pending);
    g_tick = 0;
    g_sys_hz = 133e6;
    g_running = false;
}

/* an input edge (host thread, before the slice runs): kept for the state machines that run behind */
void hal_pio_edge(int gpio, int level, uint64_t time_ns) {
    if (gpio < 0 || gpio >= 32 || (g_func[gpio] != GPIO_FUNC_PIO0 && g_func[gpio] != GPIO_FUNC_PIO1)) return;
    g_in[gpio].push_back(InEdge{time_ns, (uint8_t)(level ? 1 : 0)});
}

/* the start of a slice at the circuit's time: those behind run up to it, with every edge it brought */
bool hal_pio_idle() {
    for (const auto& b : g_b)
        for (const Sm& s : b.sm)
            if (s.enabled) return false;
    for (bool on : g_irq_on)
        if (on) return false;
    return true;
}

void hal_pio_slice(uint64_t start_ns) {
    g_slice_ns = start_ns;
    uint64_t clk = to_clk(start_ns);
    for (int bi = 0; bi < NUM_PIOS; bi++) {
        Block& b = g_b[bi];
        for (Sm& s : b.sm)
            if (s.lag) s.parked = false;
        run(bi, true, clk);
        unpark_all(b, b.now);   /* new inputs: the in-step ones waiting on a pin look again */
    }

    // the edges the behind ones have passed: only the level they left
    uint64_t oldest = UINT64_MAX;
    for (const auto& b : g_b)
        for (const Sm& s : b.sm)
            if (s.enabled && s.lag && s.next < oldest) oldest = s.next;
    uint64_t keep = oldest == UINT64_MAX ? start_ns : to_ns(oldest);
    for (int g = 0; g < 32; g++) {
        auto& e = g_in[g];
        size_t n = 0;
        while (n < e.size() && e[n].ns <= keep) g_in_base[g] = e[n++].level;
        if (n) e.erase(e.begin(), e.begin() + (long)n);
    }

    check_irqs();
    flush();
}

/* the end of a slice: those in step run to it and their edges go to the host */
void hal_pio_slice_end(uint64_t end_ns) {
    sync_to(end_ns);
    flush();
}

/* Arduino's pinMode() on a pin a PIO has: Arduino-Pico's gpio_init() gives it back to the SIO */
void hal_pio_pin_mode(int gpio) {
    if (gpio < 0 || gpio >= 32) return;
    if (g_func[gpio] == GPIO_FUNC_PIO0 || g_func[gpio] == GPIO_FUNC_PIO1) rw_gpio_set_function((uint)gpio, GPIO_FUNC_SIO);
    else g_func[gpio] = GPIO_FUNC_SIO;
}

}  // namespace rw

/* ======================================================================= gpio */
void rw_gpio_set_function(uint gpio, int fn) {
    if (gpio >= 32) return;
    if (gpio >= kGpios) {
        g_func[gpio] = (uint8_t)fn;
        return;
    }

    sync();
    int old = g_func[gpio];
    bool was_pio = old == GPIO_FUNC_PIO0 || old == GPIO_FUNC_PIO1, is_pio = fn == GPIO_FUNC_PIO0 || fn == GPIO_FUNC_PIO1;
    if (fn != GPIO_FUNC_SIO && fn != GPIO_FUNC_NULL && !is_pio)
        log_once(0x910 + (int)gpio, RW_LOG_WARN, "gpio_set_function(%u, %d): only SIO and PIO are modelled; the pin stays as it was", gpio, fn);
    if (!is_pio && fn != GPIO_FUNC_SIO && fn != GPIO_FUNC_NULL) return;
    uint64_t ns = now_ns();
    if (was_pio && !is_pio) {
        g_func[gpio] = (uint8_t)fn;
        g_sent[gpio] = 0xFF;
        emit((int)gpio, kRelease, ns);
        flush();
        return;
    }

    g_func[gpio] = (uint8_t)fn;
    if (is_pio) {
        int l = hal_pin_level((int)gpio);
        g_in_base[gpio] = (uint8_t)(l < 0 ? (g_pull[gpio] == 1) : l);
        g_in[gpio].clear();
        emit((int)gpio, kClaim, ns);
        g_sent[gpio] = 0xFF;
        pads_changed(fn - GPIO_FUNC_PIO0, to_clk(ns));
        flush();
    }
}

int rw_gpio_get_function(uint gpio) { return gpio < 32 ? g_func[gpio] : GPIO_FUNC_NULL; }

void rw_gpio_set_pulls(uint gpio, bool up, bool down) {
    if (gpio >= 32) return;
    g_pull[gpio] = (uint8_t)(up ? 1 : down ? 2 : 0);
    int f = g_func[gpio];
    if (f == GPIO_FUNC_PIO0 || f == GPIO_FUNC_PIO1) {
        sync();
        pads_changed(f - GPIO_FUNC_PIO0, to_clk(now_ns()));
        return;
    }

    if (f == GPIO_FUNC_SIO && !hal_pin_drives((int)gpio)) pinMode((uint8_t)gpio, up ? INPUT_PULLUP : down ? INPUT_PULLDOWN : INPUT);
}

bool rw_gpio_pull_up_on(uint gpio) { return gpio < 32 && g_pull[gpio] == 1; }
bool rw_gpio_pull_down_on(uint gpio) { return gpio < 32 && g_pull[gpio] == 2; }

uint32_t rw_clock_get_hz(int clk) {
    switch (clk) {
    case clk_sys: case clk_peri: return (uint32_t)(g_sys_hz + 0.5);
    case clk_usb: case clk_adc: return 48000000u;
    case clk_ref: return 12000000u;
    case clk_rtc: return 46875u;
    default: return 0;
    }
}

bool rw_set_sys_clock_khz(uint32_t khz) {
    if (khz < 10000 || khz > 300000) return false;
    sync();
    uint64_t ns = now_ns();
    g_sys_hz = khz * 1000.0;
    for (auto& b : g_b) {   /* the clocks in the new unit, from now */
        b.now = to_clk(ns);
        for (Sm& s : b.sm) s.next = b.now;
    }

    return true;
}

/* ======================================================================= irq */
void irq_set_exclusive_handler(uint num, irq_handler_t handler) {
    if (num < PIO0_IRQ_0 || num > PIO1_IRQ_1) {
        log_once(0x920 + (int)num, RW_LOG_WARN, "irq_set_exclusive_handler(%u): only the PIOs' interrupts (7-10) are modelled", num);
        return;
    }

    memset(g_handler[num - PIO0_IRQ_0], 0, sizeof g_handler[0]);
    g_handler[num - PIO0_IRQ_0][0] = handler;
}

irq_handler_t irq_get_exclusive_handler(uint num) { return num >= PIO0_IRQ_0 && num <= PIO1_IRQ_1 ? g_handler[num - PIO0_IRQ_0][0] : nullptr; }

void irq_add_shared_handler(uint num, irq_handler_t handler, uint8_t) {
    if (num < PIO0_IRQ_0 || num > PIO1_IRQ_1) return;
    for (auto& h : g_handler[num - PIO0_IRQ_0])
        if (!h) { h = handler; return; }
}

void irq_remove_handler(uint num, irq_handler_t handler) {
    if (num < PIO0_IRQ_0 || num > PIO1_IRQ_1) return;
    for (auto& h : g_handler[num - PIO0_IRQ_0])
        if (h == handler) h = nullptr;
}

void irq_set_enabled(uint num, bool enabled) {
    if (num < PIO0_IRQ_0 || num > PIO1_IRQ_1) return;
    sync();
    g_irq_on[num - PIO0_IRQ_0] = enabled;
    want_tick();
    check_irqs();
}

bool irq_is_enabled(uint num) { return num >= PIO0_IRQ_0 && num <= PIO1_IRQ_1 && g_irq_on[num - PIO0_IRQ_0]; }

/* ======================================================================= programs and state machines */
bool pio_can_add_program(PIO pio, const pio_program_t* program) { return find_offset(pio, program) >= 0; }

bool pio_can_add_program_at_offset(PIO pio, const pio_program_t* program, uint offset) {
    if (program->origin >= 0 && (uint)program->origin != offset) return false;
    uint32_t mask = program->length >= 32 ? 0xFFFFFFFFu : (1u << program->length) - 1u;
    return offset + program->length <= 32 && !(blk(pio).used & (mask << offset));
}

int pio_add_program(PIO pio, const pio_program_t* program) {
    charge(cost(500.0));
    int o = find_offset(pio, program);
    if (o < 0) {
        log(RW_LOG_ERROR, "*** PANIC ***\r\nNo program space");
        return -1;
    }

    return load(pio, program, o);
}

int pio_add_program_at_offset(PIO pio, const pio_program_t* program, uint offset) {
    charge(cost(500.0));
    if (!pio_can_add_program_at_offset(pio, program, offset)) {
        log(RW_LOG_ERROR, "*** PANIC ***\r\nNo program space");
        return -1;
    }

    return load(pio, program, (int)offset);
}

void pio_remove_program(PIO pio, const pio_program_t* program, uint loaded_offset) {
    Block& b = blk(pio);
    uint32_t mask = program->length >= 32 ? 0xFFFFFFFFu : (1u << program->length) - 1u;
    b.used &= ~(mask << loaded_offset);
    for (size_t i = 0; i < b.programs.size(); i++)
        if (b.programs[i].offset == (int)loaded_offset) { b.programs.erase(b.programs.begin() + (long)i); break; }
}

void pio_clear_instruction_memory(PIO pio) {
    Block& b = blk(pio);
    b.used = 0;
    b.programs.clear();
    for (auto& m : b.mem) m = pio_encode_jmp(0);   /* as the SDK: every slot a JMP 0 */
}

void pio_sm_claim(PIO pio, uint sm) {
    need_sm(pio, sm);
    Sm& s = smr(pio, sm);
    if (s.claimed) log(RW_LOG_ERROR, "*** PANIC ***\r\nPIO %u SM (mask %u) already claimed", pio_get_index(pio), 1u << sm);
    s.claimed = true;
}

void pio_claim_sm_mask(PIO pio, uint sm_mask) {
    for (uint i = 0; i < kSms; i++)
        if (sm_mask >> i & 1u) pio_sm_claim(pio, i);
}

void pio_sm_unclaim(PIO pio, uint sm) { smr(pio, sm).claimed = false; }

int pio_claim_unused_sm(PIO pio, bool required) {
    for (uint i = 0; i < kSms; i++) {
        if (!smr(pio, i).claimed) {
            smr(pio, i).claimed = true;
            return (int)i;
        }
    }

    if (required) log(RW_LOG_ERROR, "*** PANIC ***\r\nNo PIO state machines are available");
    return -1;
}

bool pio_sm_is_claimed(PIO pio, uint sm) { return smr(pio, sm).claimed; }

bool pio_claim_free_sm_and_add_program(const pio_program_t* program, PIO* pio, uint* sm, uint* offset) {
    for (uint p = 0; p < NUM_PIOS; p++) {
        PIO candidate = PIO_INSTANCE(p);
        if (!pio_can_add_program(candidate, program)) continue;
        int s = pio_claim_unused_sm(candidate, false);
        if (s < 0) continue;
        *pio = candidate;
        *sm = (uint)s;
        *offset = (uint)pio_add_program(candidate, program);
        return true;
    }

    return false;
}

void pio_remove_program_and_unclaim_sm(const pio_program_t* program, PIO pio, uint sm, uint offset) {
    pio_remove_program(pio, program, offset);
    pio_sm_unclaim(pio, sm);
}

int pio_sm_set_config(PIO pio, uint sm, const pio_sm_config* config) {
    sync();
    Sm& s = smr(pio, sm);
    s.clkdiv = config->clkdiv;
    s.execctrl = (config->execctrl & ~PIO_SM0_EXECCTRL_EXEC_STALLED_BITS);
    s.shiftctrl = config->shiftctrl;
    s.pinctrl = config->pinctrl;
    return 0;
}

int pio_sm_init(PIO pio, uint sm, uint initial_pc, const pio_sm_config* config) {
    charge(cost(800.0));
    need_sm(pio, sm);
    sync();
    Sm& s = smr(pio, sm);
    s.enabled = false;
    pio_sm_set_config(pio, sm, config);
    s.tx.clear();
    s.rx.clear();
    blk(pio).fdebug &= ~((0x01010101u) << sm);
    restart(s);
    s.next = blk(pio).now;
    pio_sm_exec(pio, sm, pio_encode_jmp(initial_pc));
    return 0;
}

void pio_sm_set_enabled(PIO pio, uint sm, bool enabled) {
    charge(cost(50.0));
    sync();
    Block& b = blk(pio);
    Sm& s = b.sm[sm & 3];
    if (s.enabled == enabled) return;
    s.enabled = enabled;
    if (enabled) {
        s.lag = reads_only(b, s);
        s.next = b.now;   /* it starts now; one that runs behind runs from here at the next slice's start */
        s.parked = false;
    }
}

void pio_set_sm_mask_enabled(PIO pio, uint32_t mask, bool enabled) {
    for (uint i = 0; i < kSms; i++)
        if (mask >> i & 1u) pio_sm_set_enabled(pio, i, enabled);
}

void pio_sm_restart(PIO pio, uint sm) {
    sync();
    restart(smr(pio, sm));
}

void pio_restart_sm_mask(PIO pio, uint32_t mask) {
    for (uint i = 0; i < kSms; i++)
        if (mask >> i & 1u) pio_sm_restart(pio, i);
}

void pio_sm_clkdiv_restart(PIO pio, uint sm) {
    sync();
    smr(pio, sm).next = blk(pio).now;
}

void pio_clkdiv_restart_sm_mask(PIO pio, uint32_t mask) {
    for (uint i = 0; i < kSms; i++)
        if (mask >> i & 1u) pio_sm_clkdiv_restart(pio, i);
}

void pio_enable_sm_mask_in_sync(PIO pio, uint32_t mask) {
    sync();
    for (uint i = 0; i < kSms; i++) {
        if (!(mask >> i & 1u)) continue;
        smr(pio, i).next = blk(pio).now;
        pio_sm_set_enabled(pio, i, true);
        smr(pio, i).next = blk(pio).now;
    }
}

void pio_sm_exec(PIO pio, uint sm, uint instr) {
    charge(cost(30.0));
    sync();
    exec_now((int)pio_get_index(pio), (int)(sm & 3), (uint16_t)instr);
}

bool pio_sm_is_exec_stalled(PIO pio, uint sm) {
    sync();
    const Sm& s = smr(pio, sm);
    return s.stalled && s.from_exec;
}

void pio_sm_exec_wait_blocking(PIO pio, uint sm, uint instr) {
    pio_sm_exec(pio, sm, instr);
    uint64_t wait = 1000;
    while (pio_sm_is_exec_stalled(pio, sm)) {
        rw::sleep_until(now_ns() + wait);
        if (wait < 8000) wait *= 2;
    }
}

uint8_t pio_sm_get_pc(PIO pio, uint sm) {
    sync();
    return smr(pio, sm).pc;
}

void pio_sm_set_wrap(PIO pio, uint sm, uint wrap_target, uint wrap) {
    sync();
    Sm& s = smr(pio, sm);
    s.execctrl = (s.execctrl & ~(PIO_SM0_EXECCTRL_WRAP_TOP_BITS | PIO_SM0_EXECCTRL_WRAP_BOTTOM_BITS)) | ((wrap_target & 31u) << 7) | ((wrap & 31u) << 12);
}

void pio_sm_set_out_pins(PIO pio, uint sm, uint out_base, uint out_count) {
    sync();
    Sm& s = smr(pio, sm);
    s.pinctrl = (s.pinctrl & ~(PIO_SM0_PINCTRL_OUT_BASE_BITS | PIO_SM0_PINCTRL_OUT_COUNT_BITS)) | (out_base & 31u) | ((out_count & 63u) << 20);
}

void pio_sm_set_set_pins(PIO pio, uint sm, uint set_base, uint set_count) {
    sync();
    Sm& s = smr(pio, sm);
    s.pinctrl = (s.pinctrl & ~(PIO_SM0_PINCTRL_SET_BASE_BITS | PIO_SM0_PINCTRL_SET_COUNT_BITS)) | ((set_base & 31u) << 5) | ((set_count & 7u) << 26);
}

void pio_sm_set_in_pins(PIO pio, uint sm, uint in_base) {
    sync();
    Sm& s = smr(pio, sm);
    s.pinctrl = (s.pinctrl & ~PIO_SM0_PINCTRL_IN_BASE_BITS) | ((in_base & 31u) << 15);
}

void pio_sm_set_sideset_pins(PIO pio, uint sm, uint sideset_base) {
    sync();
    Sm& s = smr(pio, sm);
    s.pinctrl = (s.pinctrl & ~PIO_SM0_PINCTRL_SIDESET_BASE_BITS) | ((sideset_base & 31u) << 10);
}

void pio_sm_set_jmp_pin(PIO pio, uint sm, uint pin) {
    sync();
    Sm& s = smr(pio, sm);
    s.execctrl = (s.execctrl & ~PIO_SM0_EXECCTRL_JMP_PIN_BITS) | ((pin & 31u) << 24);
}

void pio_sm_set_clkdiv_int_frac8(PIO pio, uint sm, uint32_t div_int, uint8_t div_frac8) {
    sync();
    smr(pio, sm).clkdiv = ((uint32_t)div_frac8 << 8) | ((div_int & 0xFFFFu) << 16);
}

/* the SDK's: SET PINS / SET PINDIRS executed five pins at a time with the state machine's SET mapping restored after */
static void set_pins_by_exec(PIO pio, uint sm, uint32_t values, uint32_t mask, bool dirs) {
    Sm& s = smr(pio, sm);
    uint32_t pinctrl = s.pinctrl, execctrl = s.execctrl;
    s.execctrl &= ~PIO_SM0_EXECCTRL_OUT_STICKY_BITS;
    for (uint g = 0; g < 32; g++) {
        if (!(mask >> g & 1u)) continue;
        s.pinctrl = (1u << 26) | (g << 5);
        pio_sm_exec(pio, sm, pio_encode_set(dirs ? pio_pindirs : pio_pins, (values >> g) & 1u));
    }

    s.pinctrl = pinctrl;
    s.execctrl = execctrl;
}

void pio_sm_set_pins(PIO pio, uint sm, uint32_t pin_values) { set_pins_by_exec(pio, sm, pin_values, 0x3FFFFFFFu, false); }
void pio_sm_set_pins_with_mask(PIO pio, uint sm, uint32_t pin_values, uint32_t pin_mask) { set_pins_by_exec(pio, sm, pin_values, pin_mask, false); }
void pio_sm_set_pindirs_with_mask(PIO pio, uint sm, uint32_t pin_dirs, uint32_t pin_mask) { set_pins_by_exec(pio, sm, pin_dirs, pin_mask, true); }

int pio_sm_set_consecutive_pindirs(PIO pio, uint sm, uint pin_base, uint pin_count, bool is_out) {
    uint32_t mask = 0;
    for (uint i = 0; i < pin_count; i++) mask |= 1u << ((pin_base + i) & 31u);
    set_pins_by_exec(pio, sm, is_out ? mask : 0u, mask, true);
    return 0;
}

/* ======================================================================= FIFOs */
void pio_sm_put(PIO pio, uint sm, uint32_t data) {
    charge(cost(20.0));
    sync();
    Block& b = blk(pio);
    Sm& s = b.sm[sm & 3];
    if (!fifo_push(s.tx, fifo_cap(s, true), data, to_clk(now_ns()))) {
        b.fdebug |= 1u << (16 + (sm & 3));   /* TXOVER: the write is lost, as on the chip */
        return;
    }

    if (s.parked) unpark_all(b, b.now);
}

uint32_t pio_sm_get(PIO pio, uint sm) {
    charge(cost(20.0));
    sync();
    Block& b = blk(pio);
    Sm& s = b.sm[sm & 3];
    if (s.rx.count == 0) {
        b.fdebug |= 1u << (8 + (sm & 3));   /* RXUNDER: reads 0 */
        return 0;
    }

    uint32_t v = fifo_pop(s.rx);
    if (s.parked) unpark_all(b, b.now);
    return v;
}

bool pio_sm_is_rx_fifo_full(PIO pio, uint sm) { sync(); const Sm& s = smr(pio, sm); return s.rx.count >= fifo_cap(s, false); }
bool pio_sm_is_rx_fifo_empty(PIO pio, uint sm) { charge(cost(10.0)); sync(); return smr(pio, sm).rx.count == 0; }
uint pio_sm_get_rx_fifo_level(PIO pio, uint sm) { sync(); return (uint)smr(pio, sm).rx.count; }
bool pio_sm_is_tx_fifo_full(PIO pio, uint sm) { charge(cost(10.0)); sync(); const Sm& s = smr(pio, sm); return s.tx.count >= fifo_cap(s, true); }
bool pio_sm_is_tx_fifo_empty(PIO pio, uint sm) { sync(); return smr(pio, sm).tx.count == 0; }
uint pio_sm_get_tx_fifo_level(PIO pio, uint sm) { sync(); return (uint)smr(pio, sm).tx.count; }

void pio_sm_clear_fifos(PIO pio, uint sm) {
    sync();
    smr(pio, sm).tx.clear();
    smr(pio, sm).rx.clear();
}

void pio_sm_drain_tx_fifo(PIO pio, uint sm) {
    sync();
    Sm& s = smr(pio, sm);
    // the SDK pulls (or outs, with autopull) until the FIFO is empty; the OSR ends with the last word
    while (s.tx.count > 0) {
        s.osr = fifo_pop(s.tx);
        s.osr_count = 0;
    }
}

void pio_sm_put_blocking(PIO pio, uint sm, uint32_t data) {
    uint64_t wait = 1000;
    for (;;) {
        sync();
        Sm& s = smr(pio, sm);
        if (s.tx.count < fifo_cap(s, true)) break;
        if (s.lag || !s.enabled) wait_slice(kForever);   /* one behind pops at the next slice */
        else {
            rw::sleep_until(now_ns() + wait);
            if (wait < 8000) wait *= 2;
        }
    }

    pio_sm_put(pio, sm, data);
}

uint32_t pio_sm_get_blocking(PIO pio, uint sm) {
    uint64_t wait = 1000;
    for (;;) {
        sync();
        Sm& s = smr(pio, sm);
        if (s.rx.count > 0) break;
        if (s.lag || !s.enabled) wait_slice(kForever);   /* one behind pushes at the start of the next slice */
        else {
            rw::sleep_until(now_ns() + wait);
            if (wait < 8000) wait *= 2;
        }
    }

    return pio_sm_get(pio, sm);
}

/* ======================================================================= interrupts */
bool pio_interrupt_get(PIO pio, uint n) {
    sync();
    return (blk(pio).irq >> (n & 7)) & 1u;
}

void pio_interrupt_clear(PIO pio, uint n) {
    sync();
    Block& b = blk(pio);
    b.irq &= ~(1u << (n & 7));
    unpark_all(b, b.now);
}

void pio_set_irqn_source_enabled(PIO pio, uint irq_index, enum pio_interrupt_source source, bool enabled) {
    pio_set_irqn_source_mask_enabled(pio, irq_index, 1u << (uint)source, enabled);
}

void pio_set_irqn_source_mask_enabled(PIO pio, uint irq_index, uint32_t source_mask, bool enabled) {
    sync();
    Block& b = blk(pio);
    if (enabled) b.inte[irq_index & 1] |= source_mask;
    else b.inte[irq_index & 1] &= ~source_mask;
    want_tick();
    check_irqs();
}

/* ======================================================================= registers */
static bool reg_at(const void* reg, uint& pio, uint& offset) {
    const char* p = (const char*)reg;
    for (pio = 0; pio < NUM_PIOS; pio++) {
        const char* base = (const char*)&rw_pio_hw[pio];
        if (p >= base && p < base + sizeof(pio_hw_t)) {
            offset = (uint)(p - base);
            return true;
        }
    }
    return false;
}

rw_pio_reg::operator uint32_t() const {
    uint p, off;
    if (!reg_at(this, p, off)) return raw;
    PIO pio = PIO_INSTANCE(p);
    Block& b = g_b[p];
    sync();
    if (off == 0x000) {
        uint32_t v = 0;
        for (int i = 0; i < kSms; i++) v |= (uint32_t)b.sm[i].enabled << i;
        return v;
    }
    if (off == 0x004) {
        uint32_t v = 0;
        for (int i = 0; i < kSms; i++) {
            const Sm& s = b.sm[i];
            v |= (uint32_t)(s.rx.count >= fifo_cap(s, false)) << i;
            v |= (uint32_t)(s.rx.count == 0) << (8 + i);
            v |= (uint32_t)(s.tx.count >= fifo_cap(s, true)) << (16 + i);
            v |= (uint32_t)(s.tx.count == 0) << (24 + i);
        }
        return v;
    }
    if (off == 0x008) return b.fdebug;
    if (off == 0x00C) {
        uint32_t v = 0;
        for (int i = 0; i < kSms; i++) v |= ((uint32_t)b.sm[i].tx.count & 15u) << (8 * i) | ((uint32_t)b.sm[i].rx.count & 15u) << (8 * i + 4);
        return v;
    }
    if (off >= 0x020 && off < 0x030) return pio_sm_get(pio, (off - 0x020) / 4);
    if (off == 0x030) return b.irq;
    if (off == 0x03C) return b.pad_out;
    if (off == 0x040) return b.pad_oe;
    if (off == 0x044) return 0x00042008u;   /* DBG_CFGINFO: 32 instructions, 4 state machines, 8-deep joined FIFOs */
    if (off >= 0x0C8 && off < 0x128) {
        const Sm& s = b.sm[(off - 0x0C8) / 0x18];
        switch ((off - 0x0C8) % 0x18) {
        case 0x00: return s.clkdiv;
        case 0x04: return s.execctrl | (s.stalled && s.from_exec ? PIO_SM0_EXECCTRL_EXEC_STALLED_BITS : 0u);
        case 0x08: return s.shiftctrl;
        case 0x0C: return s.pc;
        case 0x10: return s.cur;
        case 0x14: return s.pinctrl;
        }
    }
    if (off == 0x128) return intr(b);
    if (off >= 0x12C && off < 0x144) {
        int line = (off - 0x12C) / 12, k = ((off - 0x12C) % 12) / 4;
        if (k == 0) return b.inte[line];
        if (k == 1) return b.intf[line];
        return (intr(b) | b.intf[line]) & b.inte[line];
    }
    return raw;
}

rw_pio_reg& rw_pio_reg::operator=(uint32_t v) {
    uint p, off;
    if (!reg_at(this, p, off)) {
        raw = v;
        return *this;
    }

    PIO pio = PIO_INSTANCE(p);
    Block& b = g_b[p];
    sync();
    if (off == 0x000) {
        for (uint i = 0; i < kSms; i++) {
            if (v >> (4 + i) & 1u) pio_sm_restart(pio, i);
            if (v >> (8 + i) & 1u) pio_sm_clkdiv_restart(pio, i);
        }
        for (uint i = 0; i < kSms; i++) pio_sm_set_enabled(pio, i, (v >> i & 1u) != 0);
    } else if (off == 0x008) {
        b.fdebug &= ~v;
    } else if (off >= 0x010 && off < 0x020) {
        pio_sm_put(pio, (off - 0x010) / 4, v);
    } else if (off == 0x030) {
        b.irq &= ~(v & 0xFFu);
        unpark_all(b, b.now);
    } else if (off == 0x034) {
        b.irq |= v & 0xFFu;
        unpark_all(b, b.now);
    } else if (off >= 0x048 && off < 0x0C8) {
        b.mem[(off - 0x048) / 4] = (uint16_t)v;
    } else if (off >= 0x0C8 && off < 0x128) {
        uint sm = (off - 0x0C8) / 0x18;
        Sm& s = b.sm[sm];
        switch ((off - 0x0C8) % 0x18) {
        case 0x00: s.clkdiv = v & 0xFFFFFF00u; break;
        case 0x04: s.execctrl = v & ~PIO_SM0_EXECCTRL_EXEC_STALLED_BITS; break;
        case 0x08: s.shiftctrl = v; break;
        case 0x10: pio_sm_exec(pio, sm, v & 0xFFFFu); break;
        case 0x14: s.pinctrl = v; break;
        }
    } else if (off >= 0x12C && off < 0x144) {
        int line = (off - 0x12C) / 12, k = ((off - 0x12C) % 12) / 4;
        if (k == 0) b.inte[line] = v & 0xFFFu;
        else if (k == 1) b.intf[line] = v & 0xFFFu;
        want_tick();
        check_irqs();
    }

    raw = v;
    return *this;
}
#endif
