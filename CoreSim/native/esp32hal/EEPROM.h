/* EEPROM emulation: a sector of the chip's flash. commit() (and end()) write it, and it is read back at begin() after a
 * restart, a watchdog reset or deep sleep, as on the chip ([nvs] rw_flash.cpp); what was not committed is lost. */
#ifndef RW_EEPROM_H
#define RW_EEPROM_H
#include "Arduino.h"

class EEPROMClass {
public:
    EEPROMClass() : _data(nullptr), _size(0), _dirty(false) {}
    explicit EEPROMClass(const char* name) : _data(nullptr), _size(0), _dirty(false), _name(name) {}   /* a store of its own beside the sketch's */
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

    bool isDirty() { return _dirty; }
    template <typename T> T value(int address) {
        T v{};
        return get(address, v);
    }
    template <typename T> size_t store(int address, T v) {
        if (address < 0 || (size_t)address + sizeof(T) > _size) return 0;
        put(address, v);
        return sizeof(T);
    }
    int8_t readChar(int address) { return value<int8_t>(address); }
    uint8_t readUChar(int address) { return value<uint8_t>(address); }
    int16_t readShort(int address) { return value<int16_t>(address); }
    uint16_t readUShort(int address) { return value<uint16_t>(address); }
    uint32_t readUInt(int address) { return value<uint32_t>(address); }
    int32_t readLong(int address) { return value<int32_t>(address); }
    uint32_t readULong(int address) { return value<uint32_t>(address); }
    int64_t readLong64(int address) { return value<int64_t>(address); }
    uint64_t readULong64(int address) { return value<uint64_t>(address); }
    double readDouble(int address) { return value<double>(address); }
    bool readBool(int address) { return value<int8_t>(address) != 0; }
    size_t writeChar(int address, int8_t v) { return store(address, v); }
    size_t writeUChar(int address, uint8_t v) { return store(address, v); }
    size_t writeShort(int address, int16_t v) { return store(address, v); }
    size_t writeUShort(int address, uint16_t v) { return store(address, v); }
    size_t writeUInt(int address, uint32_t v) { return store(address, v); }
    size_t writeLong(int address, int32_t v) { return store(address, v); }
    size_t writeULong(int address, uint32_t v) { return store(address, v); }
    size_t writeLong64(int address, int64_t v) { return store(address, v); }
    size_t writeULong64(int address, uint64_t v) { return store(address, v); }
    size_t writeDouble(int address, double v) { return store(address, v); }
    size_t writeBool(int address, bool v) { return store(address, (int8_t)(v ? 1 : 0)); }
    /* a text up to its closing nought, which stands in the EEPROM too; nothing is read or written that does not fit */
    size_t readString(int address, char* value, size_t maxLen) {
        ensure();
        if (!value || address < 0) return 0;
        size_t n = 0;
        while ((size_t)address + n < _size && _data[address + n]) n++;
        if ((size_t)address + n >= _size || n >= maxLen) return 0;
        memcpy(value, _data + address, n + 1);
        return n;
    }
    String readString(int address) {
        ensure();
        size_t n = 0;
        while (address >= 0 && (size_t)address + n < _size && _data[address + n]) n++;
        return address >= 0 && (size_t)address + n < _size ? String((const char*)_data + address) : String();
    }
    size_t writeString(int address, const char* value) {
        ensure();
        const size_t n = value ? strlen(value) : 0;
        if (!value || address < 0 || (size_t)address + n + 1 > _size) return 0;
        memcpy(_data + address, value, n + 1);
        _dirty = true;
        settle();
        return n;
    }
    size_t writeString(int address, String value) { return writeString(address, value.c_str()); }
    size_t readBytes(int address, void* value, size_t maxLen) {
        ensure();
        if (!value || !maxLen || address < 0 || (size_t)address + maxLen > _size) return 0;
        memcpy(value, _data + address, maxLen);
        return maxLen;
    }
    size_t writeBytes(int address, const void* value, size_t len) {
        ensure();
        if (!value || !len || address < 0 || (size_t)address + len > _size) return 0;
        memcpy(_data + address, value, len);
        _dirty = true;
        settle();
        return len;
    }
    template <class T> T readAll(int address, T& v) { return get(address, v); }
    template <class T> size_t writeAll(int address, const T& v) { return store(address, v); }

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
    const char* _name = "eeprom";
};

extern EEPROMClass EEPROM;
#endif
