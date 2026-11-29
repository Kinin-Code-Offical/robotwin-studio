/* EEPROM emulation: a sector of the chip's flash. commit() (and end()) write it, and it is read back at begin() after a
 * restart, a watchdog reset or deep sleep, as on the chip ([nvs] rw_flash.cpp); what was not committed is lost. */
#ifndef RW_EEPROM_H
#define RW_EEPROM_H
#include "Arduino.h"

class EEPROMClass {
public:
    EEPROMClass() : _data(nullptr), _size(0), _dirty(false) {}
    bool begin(size_t size);
    void end();
#ifdef ROBOTWIN_STM32
    /* [stm32] STM32duino's EEPROM: a flash page's worth (E2END + 1: the F103's 1 KB page, the F401's 8 KB), there without
       begin(), each write going to the flash */
#if defined(ROBOTWIN_NUCLEO_F401RE)
    void ensure() { if (!_data) begin(8192); }
#else
    void ensure() { if (!_data) begin(1024); }
#endif
    void settle() { commit(); }
#else
    void ensure() {}
    void settle() {}
#endif
    uint8_t read(int address) {
        ensure();
        return (_data && address >= 0 && (size_t)address < _size) ? _data[address] : 0;
    }
    void write(int address, uint8_t val) {
        ensure();
        if (_data && address >= 0 && (size_t)address < _size) {
            _data[address] = val;
            _dirty = true;
            settle();
        }
    }
    void update(int address, uint8_t val) {
        if (read(address) != val) write(address, val);
    }
    bool commit();
    uint8_t* getDataPtr() {
        _dirty = true;
        return _data;
    }
    const uint8_t* getConstDataPtr() const { return _data; }
    uint16_t length() { return (uint16_t)_size; }
    uint8_t operator[](int address) { return read(address); }

    template <typename T> T& get(int address, T& t) {
        ensure();
        if (_data && address >= 0 && (size_t)address + sizeof(T) <= _size) memcpy((uint8_t*)&t, _data + address, sizeof(T));
        return t;
    }
    template <typename T> const T& put(int address, const T& t) {
        ensure();
        if (_data && address >= 0 && (size_t)address + sizeof(T) <= _size) {
            memcpy(_data + address, (const uint8_t*)&t, sizeof(T));
            _dirty = true;
            settle();
        }
        return t;
    }

    uint8_t readByte(int address) { return read(address); }
    size_t writeByte(int address, uint8_t value) {
        write(address, value);
        return 1;
    }
    int32_t readInt(int address) {
        int32_t v = 0;
        return get(address, v);
    }
    size_t writeInt(int address, int32_t value) {
        put(address, value);
        return 4;
    }
    float readFloat(int address) {
        float v = 0;
        return get(address, v);
    }
    size_t writeFloat(int address, float value) {
        put(address, value);
        return 4;
    }

private:
    uint8_t* _data;
    size_t _size;
    bool _dirty;
};

extern EEPROMClass EEPROM;
#endif
