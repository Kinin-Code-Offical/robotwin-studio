/* [rp2040] A Raspberry Pi Pico's second core: Arduino-Pico runs setup1() and loop1() on it when the sketch has them. */
#ifdef ROBOTWIN_RP2040
#include "Arduino.h"
#include "rw_internal.h"

void rw_no_setup1() {}
void rw_no_loop1() {}
#if defined(_MSC_VER)
#pragma comment(linker, "/alternatename:?setup1@@YAXXZ=?rw_no_setup1@@YAXXZ")
#pragma comment(linker, "/alternatename:?loop1@@YAXXZ=?rw_no_loop1@@YAXXZ")
#else
void setup1() __attribute__((weak, alias("_Z12rw_no_setup1v")));
void loop1() __attribute__((weak, alias("_Z11rw_no_loop1v")));
#endif

bool rw_has_core1() { return &loop1 != &rw_no_loop1 || &setup1 != &rw_no_setup1; }

/* [pico-w] Arduino-Pico's SerialBT (SerialBT.h): its address is the board's radio's */
#include "SerialBT.h"
SerialBT_ SerialBT;
const uint8_t* SerialBT_::rw_radio_mac_for_bt() { return rw::radio_mac(); }

void rw_core1_main() {
    setup1();
    for (;;) {
        loop1();
        rw::charge(rw::cost(1000.0));   /* the loop's own bookkeeping, as core 0's */
    }
}
#endif
