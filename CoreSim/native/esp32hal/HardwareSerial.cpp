/*
 * UART model. Output bytes are handed to the host immediately; their transmission
 * time is charged with a 128-byte hardware FIFO draining at the baud rate (a write
 * only blocks when the FIFO is full, as on the ESP32). Input bytes are pushed by the
 * host (rw_serial_rx) into a 256-byte RX buffer (setRxBufferSize to change).
 */
#include <string>
#include "Arduino.h"
#include "rw_internal.h"

void rw_hal_pin_function(int pin, int mode, int level);

namespace {
const size_t kTxFifo = 128;
const size_t kDefaultRx = 256;
const double kCostSerialCall = 200.0;

void noop_serial_event() {}
}  // namespace

/* serialEvent()/serialEvent1()/serialEvent2() are optional in the sketch (weak in the core). */
void rw_default_serial_event() { noop_serial_event(); }
#if defined(_MSC_VER)
#pragma comment(linker, "/alternatename:?serialEvent@@YAXXZ=?rw_default_serial_event@@YAXXZ")
#pragma comment(linker, "/alternatename:?serialEvent1@@YAXXZ=?rw_default_serial_event@@YAXXZ")
#pragma comment(linker, "/alternatename:?serialEvent2@@YAXXZ=?rw_default_serial_event@@YAXXZ")
#else
void serialEvent() __attribute__((weak, alias("_Z23rw_default_serial_eventv")));
void serialEvent1() __attribute__((weak, alias("_Z23rw_default_serial_eventv")));
void serialEvent2() __attribute__((weak, alias("_Z23rw_default_serial_eventv")));
#endif

/* every port's object, for the bytes the host brings ([stm32] the sketch declares USART2/3's) */
static HardwareSerial* g_port[3];

HardwareSerial Serial(0);
#ifndef ROBOTWIN_STM32
HardwareSerial Serial1(1);
HardwareSerial Serial2(2);
#endif

HardwareSerial::HardwareSerial(int uart_nr)
    : _uart(uart_nr), _begun(false), _baud(0), _rx(nullptr), _rxSize(0), _rxHead(0), _rxTail(0), _rxCount(0),
      _txDoneNs(0), _rxPin(-1), _txPin(-1), _config(SERIAL_8N1), _onReceive(nullptr) {
    if (uart_nr >= 0 && uart_nr < 3) g_port[uart_nr] = this;
}

#ifdef ROBOTWIN_STM32
#include "rw_stm32_board.h"
/* the same pin, named either way (a digital pin or PIN_Ax) */
static bool same_pin(uint32_t a, uint32_t b) {
    int x = rw_stm32_digital((int)a);
    return x >= 0 && x == rw_stm32_digital((int)b);
}

static int stm32_port(uint32_t rx, uint32_t tx) {
#if defined(ROBOTWIN_NUCLEO_F401RE)
    if (same_pin(rx, PA10) || same_pin(tx, PA9) || same_pin(rx, PB7) || same_pin(tx, PB6)) return 1;   // USART1
    if (same_pin(rx, PC7) || same_pin(tx, PC6) || same_pin(rx, PA12) || same_pin(tx, PA11)) return 2;  // USART6
    return 0;   // USART2: PA3/PA2, the ST-LINK's
#else
    if (same_pin(rx, PA3) || same_pin(tx, PA2)) return 1;
    if (same_pin(rx, PB11) || same_pin(tx, PB10)) return 2;
    return 0;   // USART1: PA10/PA9, or remapped PB7/PB6
#endif
}

HardwareSerial::HardwareSerial(uint32_t rx, uint32_t tx) : HardwareSerial(stm32_port(rx, tx)) {
    _rxPin = (int)rx;
    _txPin = (int)tx;
}

HardwareSerial::HardwareSerial(void* peripheral)
#if defined(ROBOTWIN_NUCLEO_F401RE)
    : HardwareSerial(peripheral == USART1 ? 1 : peripheral == USART6 ? 2 : 0) {}
#else
    : HardwareSerial(peripheral == USART2 ? 1 : peripheral == USART3 ? 2 : 0) {}
#endif
#endif

HardwareSerial::~HardwareSerial() {
    if (_rx) rw::heap_free(_rx);
    _rx = nullptr;
}

/* [uart-pins] keep in sync with Esp32RadioOp.UartPins: in i32 port, i32 rx, i32 tx, u32 config */
static const int kUartPins = 0x67;

void HardwareSerial::announcePins() {
    int32_t in[4] = {_uart, _rxPin, _txPin, (int32_t)_config};
    rw::radio(kUartPins, in, (int)sizeof in, nullptr, 0);
}

void HardwareSerial::begin(unsigned long baud, uint32_t config, int8_t rxPin, int8_t txPin, bool, unsigned long, uint8_t) {
    rw::charge(rw::cost(20000.0));
    if (baud == 0) baud = 115200;
    _baud = (uint32_t)baud;
    if (!_rx) {
        _rxSize = kDefaultRx;
        _rx = static_cast<uint8_t*>(rw::heap_alloc(_rxSize));
    }

    _begun = true;
    _config = config ? config : SERIAL_8N1;
#ifdef ROBOTWIN_RP2040
    /* [rp2040] Arduino-Pico: Serial is the USB port (no pads); Serial1 is UART0 on GP0 (TX) / GP1 (RX), Serial2 UART1 on
       GP8 / GP9, unless setTX()/setRX() chose others before begin() */
    static const int kDefaultRxPins[3] = {-1, 1, 9};
    static const int kDefaultTxPins[3] = {-1, 0, 8};
    int u = _uart >= 0 && _uart < 3 ? _uart : 0;
    if (_rxPin < 0) _rxPin = rxPin >= 0 ? rxPin : kDefaultRxPins[u];
    if (_txPin < 0) _txPin = txPin >= 0 ? txPin : kDefaultTxPins[u];
#elif defined(ROBOTWIN_STM32)
#if defined(ROBOTWIN_NUCLEO_F401RE)
    /* [stm32] USART2 on PA3 (RX) / PA2 (TX), USART1 on PA10 / PA9, USART6 on PC7 / PC6, unless set otherwise */
    static const int kDefaultRxPins[3] = {PA3, PA10, PC7};
    static const int kDefaultTxPins[3] = {PA2, PA9, PC6};
#else
    /* [stm32] USART1 on PA10 (RX) / PA9 (TX), USART2 on PA3 / PA2, USART3 on PB11 / PB10, unless set otherwise */
    static const int kDefaultRxPins[3] = {PA10, PA3, PB11};
    static const int kDefaultTxPins[3] = {PA9, PA2, PB10};
#endif
    int u = _uart >= 0 && _uart < 3 ? _uart : 0;
    if (_rxPin < 0) _rxPin = rxPin >= 0 ? rxPin : kDefaultRxPins[u];
    if (_txPin < 0) _txPin = txPin >= 0 ? txPin : kDefaultTxPins[u];
    _rxPin = rw_stm32_digital(_rxPin);   // the model's digital pins (PIN_Ax as well)
    _txPin = rw_stm32_digital(_txPin);
#else
    static const int kDefaultRxPins[3] = {3, 9, 16};
    static const int kDefaultTxPins[3] = {1, 10, 17};
    int u = _uart >= 0 && _uart < 3 ? _uart : 0;
    _rxPin = rxPin >= 0 ? rxPin : kDefaultRxPins[u];
    _txPin = txPin >= 0 ? txPin : kDefaultTxPins[u];
#endif
    // The TX pad idles high (UART mark level); RX has its pull-up enabled.
#if defined(ROBOTWIN_RP2040) || defined(ROBOTWIN_STM32)
    auto flashPad = [](int) { return false; };   // [rp2040] the Pico's flash has pads of its own; [stm32] the flash is inside
#else
    auto flashPad = [](int p) { return p >= 6 && p <= 11; };   // the ESP32's SPI flash
#endif
    if (_txPin >= 0 && !flashPad(_txPin)) rw_hal_pin_function(_txPin, OUTPUT, 1);
    if (_rxPin >= 0 && !flashPad(_rxPin)) rw_hal_pin_function(_rxPin, INPUT_PULLUP, 1);
    if (rw::has_api && rw::api.serial_begin) {
        rw::ApiScope s;
        rw::api.serial_begin(rw::api.user, _uart, _baud);
    }
    announcePins();
}

void HardwareSerial::end(bool) {
    flush();
    _begun = false;
}

void HardwareSerial::updateBaudRate(unsigned long baud) {
    if (baud) _baud = (uint32_t)baud;
    if (_begun && rw::has_api && rw::api.serial_begin) {
        rw::ApiScope s;
        rw::api.serial_begin(rw::api.user, _uart, _baud);
    }
}

uint32_t HardwareSerial::baudRate() { return _baud; }

int HardwareSerial::available(void) {
    rw::charge(rw::cost(kCostSerialCall));
    return (int)_rxCount;
}

int HardwareSerial::availableForWrite(void) {
    if (!_begun) return 0;
    uint64_t now = rw::now_ns();
    double byte_ns = 1e10 / (double)(_baud ? _baud : 115200);
    double queued = _txDoneNs > now ? (double)(_txDoneNs - now) / byte_ns : 0.0;
    int free_bytes = (int)kTxFifo - (int)(queued + 0.999);
    return free_bytes < 0 ? 0 : free_bytes;
}

int HardwareSerial::peek(void) {
    rw::charge(rw::cost(kCostSerialCall));
    if (_rxCount == 0) return -1;
    return _rx[_rxTail];
}

int HardwareSerial::read(void) {
    rw::charge(rw::cost(kCostSerialCall));
    if (_rxCount == 0) return -1;
    uint8_t c = _rx[_rxTail];
    _rxTail = (_rxTail + 1) % _rxSize;
    _rxCount--;
    return c;
}

size_t HardwareSerial::read(uint8_t* buffer, size_t size) {
    size_t n = 0;
    while (n < size && _rxCount > 0) buffer[n++] = (uint8_t)read();
    return n;
}

size_t HardwareSerial::readBytes(char* buffer, size_t length) { return Stream::readBytes(buffer, length); }

void HardwareSerial::flush(void) {
    if (_txDoneNs > rw::now_ns()) rw::sleep_until(_txDoneNs);
}

void HardwareSerial::flush(bool txOnly) {
    flush();
    if (!txOnly) {
        _rxHead = _rxTail = _rxCount = 0;
    }
}

size_t HardwareSerial::write(uint8_t c) { return write(&c, 1); }

struct HardwareSerial::Back {
    HardwareSerial* port;
    std::string bytes;
};

size_t HardwareSerial::write(const uint8_t* buffer, size_t size) {
    rw::charge(rw::cost(kCostSerialCall));
    if (!_begun || !buffer || size == 0) return 0;
    if (rw::has_api && rw::api.serial_write) {
        rw::ApiScope s;
        rw::api.serial_write(rw::api.user, _uart, buffer, (int)size);
    }

    // Transmission time: bytes leave at the baud rate; the caller only waits when the FIFO is full.
    uint64_t now = rw::now_ns();
    uint64_t byte_ns = (uint64_t)(1e10 / (double)(_baud ? _baud : 115200) + 0.5);
    uint64_t start = _txDoneNs > now ? _txDoneNs : now;
    _txDoneNs = start + byte_ns * size;
    uint64_t backlog = _txDoneNs - now;
    uint64_t allowed = byte_ns * kTxFifo;
    if (_loopback) {
        // [seri-geri] each byte is back when its stop bit has gone out; bytes written together come as one
        Back* b = new Back{this, std::string(reinterpret_cast<const char*>(buffer), size)};
        rw::schedule_event(_txDoneNs, [](void* p) {
            Back* back = static_cast<Back*>(p);
            back->port->rwPush(reinterpret_cast<const uint8_t*>(back->bytes.data()), (int)back->bytes.size());
            delete back;
        }, b);
    }

    if (backlog > allowed) rw::charge(backlog - allowed);
    return size;
}

size_t HardwareSerial::setRxBufferSize(size_t new_size) {
    if (new_size < 16) new_size = 16;
    uint8_t* p = static_cast<uint8_t*>(rw::heap_alloc(new_size));
    if (!p) return 0;
    size_t n = 0;
    while (_rxCount > 0 && n < new_size) {
        p[n++] = _rx[_rxTail];
        _rxTail = (_rxTail + 1) % _rxSize;
        _rxCount--;
    }

    if (_rx) rw::heap_free(_rx);
    _rx = p;
    _rxSize = new_size;
    _rxHead = n % new_size;
    _rxTail = 0;
    _rxCount = n;
    return new_size;
}

size_t HardwareSerial::setTxBufferSize(size_t new_size) { return new_size; }

bool HardwareSerial::setPins(int8_t rxPin, int8_t txPin, int8_t, int8_t) {
    if (rxPin >= 0) _rxPin = rxPin;
    if (txPin >= 0) _txPin = txPin;
    if (_begun) announcePins();
    return true;
}

void HardwareSerial::onReceive(OnReceiveCb function, bool) { _onReceive = function; }

int HardwareSerial::rwPush(const uint8_t* data, int length) {
    if (!_rx) {
        _rxSize = kDefaultRx;
        _rx = static_cast<uint8_t*>(rw::heap_alloc(_rxSize));
        if (!_rx) return 0;
    }

    int n = 0;
    while (n < length && _rxCount < _rxSize) {
        _rx[_rxHead] = data[n++];
        _rxHead = (_rxHead + 1) % _rxSize;
        _rxCount++;
    }

    if (n > 0) {
        rw::notify(this);
        if (_onReceive && _begun) rw::raise_isr([](void* port) { static_cast<HardwareSerial*>(port)->_onReceive(); }, this);
    }

    return n;
}

void HardwareSerial::waitForData(unsigned long deadlineMillis) {
    uint64_t deadline = rw::ms_to_ns(deadlineMillis) + rw::config.time_origin_ns;
    if (_rxCount > 0) return;
    rw::wait_on(this, deadline);
}

void uart_internal_loopback(uint8_t uartNum, int8_t) {
    if (uartNum < 3 && g_port[uartNum]) g_port[uartNum]->rwLoopback(true);
}

namespace rw {

int serial_rx_push(int port, const uint8_t* data, int length) {
    return port >= 0 && port < 3 && g_port[port] ? g_port[port]->rwPush(data, length) : 0;
}

void run_serial_events() {
    if (serialEvent != rw_default_serial_event && g_port[0] && g_port[0]->rwHasData()) serialEvent();
    if (serialEvent1 != rw_default_serial_event && g_port[1] && g_port[1]->rwHasData()) serialEvent1();
    if (serialEvent2 != rw_default_serial_event && g_port[2] && g_port[2]->rwHasData()) serialEvent2();
}

}  // namespace rw

/* printf()/ets_printf(): ESP32 stdout is UART0 at 115200 even before Serial.begin(). */
extern "C" int rw_printf(const char* format, ...) {
    char loc[256];
    va_list ap;
    va_start(ap, format);
    int len = vsnprintf(loc, sizeof loc, format, ap);
    va_end(ap);
    if (len <= 0) return len;
    char* text = loc;
    char* heap = nullptr;
    if ((size_t)len >= sizeof loc) {
        heap = new char[(size_t)len + 1];
        va_start(ap, format);
        vsnprintf(heap, (size_t)len + 1, format, ap);
        va_end(ap);
        text = heap;
    }

    rw::charge(rw::cost(kCostSerialCall) + (uint64_t)len * 86806ull);
    if (rw::has_api && rw::api.serial_write) {
        rw::ApiScope s;
        rw::api.serial_write(rw::api.user, 0, reinterpret_cast<const uint8_t*>(text), len);
    }

    delete[] heap;
    return len;
}
