/* [cizim-zamanlayici] FreeRTOS's event groups, stream buffers and message buffers on the simulation's scheduler. */
#include <string.h>
#include <new>
#include "Arduino.h"
#include "freertos/event_groups.h"
#include "freertos/message_buffer.h"
#include "rw_internal.h"

using namespace rw;

namespace {

const double kCostRtos = 300.0;
const EventBits_t kKernelBits = 0xff000000u;   /* eventEVENT_BITS_CONTROL_BYTES */

/* A task waiting for bits. It is on that task's own stack, and leaves the group however the wait ends (the task may be deleted). */
struct Waiter {
    rw_event_group* group;
    EventBits_t bits;
    bool all;
    bool clear;
    bool done;
    EventBits_t value;
    Waiter* next;
    Waiter(rw_event_group* g, EventBits_t wanted, bool every, bool clears);
    ~Waiter();
};

bool met(EventBits_t have, EventBits_t wanted, bool all) { return all ? (have & wanted) == wanted : (have & wanted) != 0; }

}  // namespace

struct rw_event_group {
    EventBits_t bits;
    Waiter* first;
    bool fixed;
};

namespace {

Waiter::Waiter(rw_event_group* g, EventBits_t wanted, bool every, bool clears)
    : group(g), bits(wanted), all(every), clear(clears), done(false), value(0), next(nullptr) {
    Waiter** last = &g->first;
    while (*last) last = &(*last)->next;
    *last = this;
}

Waiter::~Waiter() {
    if (!group) return;
    for (Waiter** p = &group->first; *p; p = &(*p)->next)
        if (*p == this) { *p = next; break; }
}

/* The waits the bits fulfil end with the bits as they are now; what those clear goes after all of them have been looked at. */
void set_bits(rw_event_group* g, EventBits_t bits) {
    g->bits |= bits;
    EventBits_t clear = 0;
    for (Waiter** p = &g->first; *p;) {
        Waiter* w = *p;
        if (!met(g->bits, w->bits, w->all)) { p = &w->next; continue; }
        *p = w->next;
        w->group = nullptr;
        w->done = true;
        w->value = g->bits;
        if (w->clear) clear |= w->bits;
        notify(w);
    }
    g->bits &= ~clear;
}

EventBits_t wait_bits(rw_event_group* g, EventBits_t bits, bool clear, bool all, TickType_t ticks) {
    if (!met(g->bits, bits, all) && can_block(ticks)) {
        uint64_t deadline = wait_deadline(ticks);
        Waiter w(g, bits, all, clear);
        while (!w.done && now_ns() < deadline) wait_on(&w, deadline);
        if (w.done) return w.value;
    }

    EventBits_t value = g->bits;
    if (clear && met(value, bits, all)) g->bits &= ~bits;
    return value;
}

}  // namespace

extern "C" EventGroupHandle_t xEventGroupCreate(void) {
    charge(cost(kCostRtos));
    return new rw_event_group();
}

extern "C" EventGroupHandle_t xEventGroupCreateStatic(StaticEventGroup_t* buffer) {
    static_assert(sizeof(rw_event_group) <= sizeof(StaticEventGroup_t), "StaticEventGroup_t holds an event group");
    charge(cost(kCostRtos));
    configASSERT(buffer);
    if (!buffer) return nullptr;
    rw_event_group* g = new (buffer) rw_event_group();
    g->fixed = true;
    return g;
}

extern "C" void vEventGroupDelete(EventGroupHandle_t g) {
    charge(cost(kCostRtos));
    if (!g) return;
    while (Waiter* w = g->first) {      // who waits goes on with no bits
        g->first = w->next;
        w->group = nullptr;
        w->done = true;
        notify(w);
    }
    if (!g->fixed) delete g;
}

extern "C" EventBits_t xEventGroupWaitBits(EventGroupHandle_t g, EventBits_t bits, BaseType_t clear, BaseType_t all, TickType_t ticks) {
    charge(cost(kCostRtos));
    configASSERT(g);
    configASSERT((bits & kKernelBits) == 0);
    configASSERT(bits != 0);
    return g ? wait_bits(g, bits, clear != pdFALSE, all != pdFALSE, ticks) : 0;
}

extern "C" EventBits_t xEventGroupSetBits(EventGroupHandle_t g, EventBits_t bits) {
    charge(cost(kCostRtos));
    configASSERT(g);
    configASSERT((bits & kKernelBits) == 0);
    if (!g) return 0;
    set_bits(g, bits);
    return g->bits;
}

extern "C" BaseType_t xEventGroupSetBitsFromISR(EventGroupHandle_t g, EventBits_t bits, BaseType_t* woken) {
    if (woken) *woken = pdTRUE;
    xEventGroupSetBits(g, bits);
    return pdPASS;
}

extern "C" EventBits_t xEventGroupClearBits(EventGroupHandle_t g, EventBits_t bits) {
    charge(cost(kCostRtos));
    configASSERT(g);
    if (!g) return 0;
    EventBits_t before = g->bits;
    g->bits &= ~bits;
    return before;
}

extern "C" BaseType_t xEventGroupClearBitsFromISR(EventGroupHandle_t g, EventBits_t bits) {
    xEventGroupClearBits(g, bits);
    return pdPASS;
}

extern "C" EventBits_t xEventGroupGetBits(EventGroupHandle_t g) { return xEventGroupClearBits(g, 0); }
extern "C" EventBits_t xEventGroupGetBitsFromISR(EventGroupHandle_t g) { return xEventGroupClearBits(g, 0); }

extern "C" EventBits_t xEventGroupSync(EventGroupHandle_t g, EventBits_t set, EventBits_t wait, TickType_t ticks) {
    charge(cost(kCostRtos));
    configASSERT(g);
    configASSERT((wait & kKernelBits) == 0);
    configASSERT(wait != 0);
    if (!g) return 0;
    EventBits_t now = g->bits | set;
    set_bits(g, set);
    if (met(now, wait, true)) {      // the last one to arrive: the others have been let go, and the bits with them
        g->bits &= ~wait;
        return now;
    }
    return wait_bits(g, wait, true, true, ticks);
}

/* ======================================================================= stream and message buffers */
struct rw_stream_buffer {
    uint8_t* data;
    size_t size;
    size_t head;
    size_t count;
    size_t trigger;
    bool messages;
    bool fixed;
};

namespace {

const size_t kLength = 4;   /* before each message: configMESSAGE_BUFFER_LENGTH_TYPE is the chip's size_t */

void put(rw_stream_buffer* s, const void* from, size_t n) {
    size_t at = (s->head + s->count) % s->size;
    size_t first = n < s->size - at ? n : s->size - at;
    memcpy(s->data + at, from, first);
    memcpy(s->data, static_cast<const uint8_t*>(from) + first, n - first);
    s->count += n;
}

void copy_out(const rw_stream_buffer* s, void* to, size_t n) {
    size_t first = n < s->size - s->head ? n : s->size - s->head;
    memcpy(to, s->data + s->head, first);
    memcpy(static_cast<uint8_t*>(to) + first, s->data, n - first);
}

void take(rw_stream_buffer* s, void* to, size_t n) {
    copy_out(s, to, n);
    s->head = (s->head + n) % s->size;
    s->count -= n;
}

}  // namespace

extern "C" StreamBufferHandle_t rw_stream_buffer_create(size_t size, size_t trigger, BaseType_t messages, uint8_t* storage, StaticStreamBuffer_t* at) {
    static_assert(sizeof(rw_stream_buffer) <= sizeof(StaticStreamBuffer_t), "StaticStreamBuffer_t holds a stream buffer");
    charge(cost(kCostRtos));
    configASSERT(size > (messages ? kLength : 0));
    configASSERT(trigger <= size);
    bool fixed = storage || at;
    if (size == 0 || (fixed && (!storage || !at || size < 2))) return nullptr;
    rw_stream_buffer* s = fixed ? new (at) rw_stream_buffer() : new rw_stream_buffer();
    s->fixed = fixed;
    s->size = fixed ? size - 1 : size;      // the kernel keeps one byte of the caller's storage free, and adds one to its own
    s->data = fixed ? storage : new uint8_t[size];
    s->messages = messages != pdFALSE;
    s->trigger = trigger ? trigger : 1;
    return s;
}

extern "C" void vStreamBufferDelete(StreamBufferHandle_t s) {
    if (!s || s->fixed) return;
    delete[] s->data;
    delete s;
}

extern "C" size_t xStreamBufferSpacesAvailable(StreamBufferHandle_t s) { return s ? s->size - s->count : 0; }
extern "C" size_t xStreamBufferBytesAvailable(StreamBufferHandle_t s) { return s ? s->count : 0; }

extern "C" size_t xStreamBufferSend(StreamBufferHandle_t s, const void* data, size_t length, TickType_t ticks) {
    charge(cost(kCostRtos));
    configASSERT(s);
    if (!s || !data) return 0;
    size_t need = length + (s->messages ? kLength : 0);
    if (need > s->size) {
        if (s->messages) ticks = 0;         // it will never fit
        else need = s->size;
    }

    if (can_block(ticks)) {
        uint64_t deadline = wait_deadline(ticks);
        while (s->size - s->count < need && now_ns() < deadline) wait_on(s, deadline);
    }

    size_t space = s->size - s->count;
    if (s->messages) {
        if (space < need) return 0;
        uint32_t n = (uint32_t)length;
        put(s, &n, kLength);
    } else if (length > space) {
        length = space;
    }

    put(s, data, length);
    if (s->count >= s->trigger) notify(s);
    return length;
}

extern "C" size_t xStreamBufferNextMessageLengthBytes(StreamBufferHandle_t s) {
    if (!s || !s->messages || s->count <= kLength) return 0;
    uint32_t n = 0;
    copy_out(s, &n, kLength);
    return n;
}

extern "C" size_t xStreamBufferReceive(StreamBufferHandle_t s, void* data, size_t length, TickType_t ticks) {
    charge(cost(kCostRtos));
    configASSERT(s);
    if (!s || !data) return 0;
    size_t nothing = s->messages ? kLength : 0;
    if (s->count <= nothing && can_block(ticks)) {
        uint64_t deadline = wait_deadline(ticks);
        while ((s->count <= nothing || s->count < s->trigger) && now_ns() < deadline) wait_on(s, deadline);
    }

    if (s->count <= nothing) return 0;
    if (s->messages) {
        size_t next = xStreamBufferNextMessageLengthBytes(s);
        if (next > length) return 0;        // it stays for a larger buffer
        uint32_t n;
        take(s, &n, kLength);
        length = next;
    } else if (length > s->count) {
        length = s->count;
    }

    take(s, data, length);
    if (length) notify(s);
    return length;
}

extern "C" size_t xStreamBufferSendFromISR(StreamBufferHandle_t s, const void* data, size_t length, BaseType_t* woken) {
    if (woken) *woken = pdTRUE;
    return xStreamBufferSend(s, data, length, 0);
}

extern "C" size_t xStreamBufferReceiveFromISR(StreamBufferHandle_t s, void* data, size_t length, BaseType_t* woken) {
    if (woken) *woken = pdTRUE;
    return xStreamBufferReceive(s, data, length, 0);
}

extern "C" BaseType_t xStreamBufferIsFull(StreamBufferHandle_t s) { return s && s->size - s->count <= (s->messages ? kLength : 0) ? pdTRUE : pdFALSE; }
extern "C" BaseType_t xStreamBufferIsEmpty(StreamBufferHandle_t s) { return s && s->count == 0 ? pdTRUE : pdFALSE; }

extern "C" BaseType_t xStreamBufferReset(StreamBufferHandle_t s) {
    if (!s) return pdFAIL;
    s->head = s->count = 0;
    notify(s);
    return pdPASS;
}

extern "C" BaseType_t xStreamBufferSetTriggerLevel(StreamBufferHandle_t s, size_t trigger) {
    if (!s || trigger > s->size) return pdFALSE;
    s->trigger = trigger ? trigger : 1;
    return pdTRUE;
}
