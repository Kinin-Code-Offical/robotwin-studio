#pragma once
/*
 * [pico-w] Arduino-Pico's SerialBT: Bluetooth Classic's Serial Port Profile on a Pico W's CYW43439 (BTstack on the board),
 * here on the world's radio as an ESP32's BluetoothSerial is (Sandbox/Radio/RadioMedium.Spp.cs): discoverable under its name,
 * one client at a time, the bytes in order. setName() before begin(); its default name is BTstack's "PicoW Serial " with the
 * board's address in place of the 00:00:00:00:00:00 it carries; the baud rate and frame begin() takes mean nothing over the
 * air. `while (SerialBT)` holds while a client is connected.
 */
#include "BluetoothSerial.h"

class SerialBT_ : public BluetoothSerial {
public:
    bool setName(const char* name) {
        _name = name ? String(name) : String();
        return true;
    }
    void begin(unsigned long baud = 115200, uint32_t config = SERIAL_8N1) {
        (void)baud;
        (void)config;
        String name = _name;
        if (name.length() == 0) {
            const uint8_t* m = rw_radio_mac_for_bt();
            char a[32];
            snprintf(a, sizeof a, "PicoW Serial %02X:%02X:%02X:%02X:%02X:%02X", m[0], m[1], m[2], m[3], m[4], m[5]);
            name = a;
        }
        BluetoothSerial::begin(name);
    }
    void end() { BluetoothSerial::end(); }
    explicit operator bool() { return connected(0); }
    void setFIFOSize(size_t) {}

private:
    static const uint8_t* rw_radio_mac_for_bt();
    String _name;
};

extern SerialBT_ SerialBT;
