/* HardwareSerial: UART0..2. Output goes to the host's serial monitor, input comes from SendSerial(). */
#ifndef RW_HARDWARE_SERIAL_H
#define RW_HARDWARE_SERIAL_H
#ifdef __cplusplus
#include <functional>
#include "Stream.h"

/* the core's receive errors (onReceiveError()); the simulated line has none of its own */
typedef enum { UART_NO_ERROR, UART_BREAK_ERROR, UART_BUFFER_FULL_ERROR, UART_FIFO_OVF_ERROR, UART_FRAME_ERROR, UART_PARITY_ERROR } hardwareSerial_error_t;
typedef enum { UART_CLK_SRC_DEFAULT = 0, UART_CLK_SRC_APB = 4, UART_CLK_SRC_REF_TICK = 6 } SerialClkSrc;
typedef std::function<void(void)> OnReceiveCb;
typedef std::function<void(hardwareSerial_error_t)> OnReceiveErrorCb;
/* the transmitter's signal onto the port's own receiver, inside the chip (the pin named is the receiver's) */
void uart_internal_loopback(uint8_t uartNum, int8_t rxPin);

#define SERIAL_5N1 0x8000010
#define SERIAL_6N1 0x8000014
#define SERIAL_7N1 0x8000018
#define SERIAL_8N1 0x800001c
#define SERIAL_5N2 0x8000030
#define SERIAL_6N2 0x8000034
#define SERIAL_7N2 0x8000038
#define SERIAL_8N2 0x800003c
#define SERIAL_5E1 0x8000012
#define SERIAL_6E1 0x8000016
#define SERIAL_7E1 0x800001a
#define SERIAL_8E1 0x800001e
#define SERIAL_5O1 0x8000013
#define SERIAL_6O1 0x8000017
#define SERIAL_7O1 0x800001b
#define SERIAL_8O1 0x800001f

#ifdef ROBOTWIN_STM32
/* [stm32] STM32duino names a UART by its peripheral or by its pins */
#if defined(ROBOTWIN_NUCLEO_F401RE)
#define USART1 ((void*)(uintptr_t)0x40011000u)
#define USART2 ((void*)(uintptr_t)0x40004400u)
#define USART6 ((void*)(uintptr_t)0x40011400u)
#else
#define USART1 ((void*)(uintptr_t)0x40013800u)
#define USART2 ((void*)(uintptr_t)0x40004400u)
#define USART3 ((void*)(uintptr_t)0x40004800u)
#endif
#endif

class HardwareSerial : public Stream {
public:
    explicit HardwareSerial(int uart_nr);
#ifdef ROBOTWIN_STM32
    /* [stm32] HardwareSerial Serial2(PA3, PA2): its RX and TX pins pick the USART (a Blue Pill's 1: PA10/PA9 or PB7/PB6,
       2: PA3/PA2, 3: PB11/PB10; a Nucleo-F401RE's 2: PA3/PA2, 1: PA10/PA9 or PB7/PB6, 6: PC7/PC6 or PA12/PA11) */
    HardwareSerial(uint32_t rx, uint32_t tx);
    explicit HardwareSerial(void* peripheral);
    void setRx(uint32_t pin) { _rxPin = (int)pin; }
    void setTx(uint32_t pin) { _txPin = (int)pin; }
#endif
    ~HardwareSerial();

    void begin(unsigned long baud, uint32_t config = SERIAL_8N1, int8_t rxPin = -1, int8_t txPin = -1,
               bool invert = false, unsigned long timeout_ms = 20000UL, uint8_t rxfifo_full_thrhd = 112);
    void end(bool fullyTerminate = true);
    void updateBaudRate(unsigned long baud);
    uint32_t baudRate();
    operator bool() const { return true; }

    int available(void) override;
    int availableForWrite(void) override;
    int peek(void) override;
    int read(void) override;
    size_t read(uint8_t* buffer, size_t size);
    size_t read(char* buffer, size_t size) { return read(reinterpret_cast<uint8_t*>(buffer), size); }
    size_t readBytes(char* buffer, size_t length) override;
    size_t readBytes(uint8_t* buffer, size_t length) override { return readBytes(reinterpret_cast<char*>(buffer), length); }
    void flush(void) override;
    void flush(bool txOnly);

    size_t write(uint8_t) override;
    size_t write(const uint8_t* buffer, size_t size) override;
    using Print::write;
    inline size_t write(const char* buffer, size_t size) { return write(reinterpret_cast<const uint8_t*>(buffer), size); }
    inline size_t write(unsigned long n) { return write((uint8_t)n); }
    inline size_t write(long n) { return write((uint8_t)n); }
    inline size_t write(unsigned int n) { return write((uint8_t)n); }
    inline size_t write(int n) { return write((uint8_t)n); }

    size_t setRxBufferSize(size_t new_size);
    size_t setTxBufferSize(size_t new_size);
    void setDebugOutput(bool) {}
    void setRxInvert(bool) {}
    bool setPins(int8_t rxPin, int8_t txPin, int8_t ctsPin = -1, int8_t rtsPin = -1);
#ifdef ROBOTWIN_RP2040
    /* [rp2040] Arduino-Pico's SerialUART: the pads are chosen before begin() */
    bool setRX(int pin) { _rxPin = pin; if (_begun) announcePins(); return true; }
    bool setTX(int pin) { _txPin = pin; if (_begun) announcePins(); return true; }
    bool setPinout(int tx, int rx) { _txPin = tx; _rxPin = rx; if (_begun) announcePins(); return true; }
    bool setFIFOSize(size_t) { return true; }
#endif
    bool setRxTimeout(uint8_t) { return true; }
    bool setRxFIFOFull(uint8_t) { return true; }
    void onReceive(OnReceiveCb function, bool onlyOnTimeout = false);
    void onReceiveError(OnReceiveErrorCb function) { _onReceiveError = function; }
    bool setClockSource(SerialClkSrc) { return true; }
    void rwLoopback(bool on) { _loopback = on; }

    /* Simulator side: bytes arriving from the host. Returns how many fitted into the RX buffer. */
    int rwPush(const uint8_t* data, int length);
    bool rwHasData() const { return _rxCount > 0; }

protected:
    void waitForData(unsigned long deadlineMillis) override;

private:
    int _uart;
    bool _begun;
    uint32_t _baud;
    uint8_t* _rx;
    size_t _rxSize;
    size_t _rxHead;
    size_t _rxTail;
    size_t _rxCount;
    unsigned long long _txDoneNs;
    int _rxPin;
    int _txPin;
    uint32_t _config;
    OnReceiveCb _onReceive;
    OnReceiveErrorCb _onReceiveError;
    bool _loopback = false;
    struct Back;
    void announcePins();   // [uart-pins] the host puts the port's frames on these pads
};

extern HardwareSerial Serial;
#if defined(ROBOTWIN_NUCLEO_F401RE)
/* [stm32] a Nucleo's Serial is USART2 (Serial2, SERIAL_UART_INSTANCE 2: the ST-LINK's virtual COM port on PA2/PA3);
   USART1 and USART6 are the sketch's to declare */
#define Serial2 Serial
#elif defined(ROBOTWIN_STM32)
/* [stm32] a Blue Pill's generic Serial is USART1 (Serial1); USART2 and USART3 are the sketch's to declare */
#define Serial1 Serial
#else
extern HardwareSerial Serial1;
extern HardwareSerial Serial2;
#endif
#define Serial0 Serial

void serialEvent(void);
void serialEvent1(void);
void serialEvent2(void);

#endif
#endif
