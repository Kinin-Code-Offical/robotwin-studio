#pragma once
/*
 * [nimble] NimBLE-Arduino 2.6.0's API (h2zero/NimBLE-Arduino) for the fast mode, on the world's radio medium as the ESP32's
 * Bluedroid BLE is (rw_ble.h): the classes, callbacks and defaults are the library's own:
 *
 *  - NimBLEAdvertising starts with the flags only (LE General Discoverable, BR/EDR not supported): the name, the services
 *    and a scan response go out only when the sketch adds them. Connectable advertising every 30 ms (the default 30–60 ms
 *    range's lower end, the controller's to pick).
 *  - NimBLEScan is passive with the duplicate filter on by default (a 30 ms window every 30 ms): a device is reported once
 *    a scan, its scan response only with setActiveScan(true). start() scans in the background (its callbacks from the host
 *    task), getResults(ms) waits for it.
 *  - A server's characteristic is asked for its value on each read (onRead() first), a write sets it (onWrite() after), a
 *    client's CCCD write is onSubscribe(); advertiseOnDisconnect() is off by default.
 *  - The client: connect() waits for the link and the MTU exchange, getService()/getCharacteristic() discover over ATT a
 *    connection interval (15 ms) per request, subscribe() finds the CCCD and writes it, readValue() waits for the server's
 *    answer, writeValue(.., true) for its write response.
 *  - What is not simulated: security (pairing, bonding, encryption: the callbacks are never called), extended advertising,
 *    L2CAP channels, PHY and data length updates; the MTU reported is ATT's default 23.
 */
#include "Arduino.h"
#include <string>
#include <vector>
#include <functional>
#include <type_traits>
#include <stdint.h>
#include <string.h>
#include <time.h>

#define BLE_HS_CONN_HANDLE_NONE 0xFFFF
#define BLE_ERR_REM_USER_CONN_TERM 0x13
#define BLE_HS_ERR_HCI_BASE 0x200
#define BLE_ATT_ATTR_MAX_LEN 512
#define BLE_ADDR_PUBLIC 0
#define BLE_ADDR_RANDOM 1
#define BLE_HS_FOREVER INT32_MAX

#define BLE_GATT_CHR_F_BROADCAST 0x0001
#define BLE_GATT_CHR_F_READ 0x0002
#define BLE_GATT_CHR_F_WRITE_NO_RSP 0x0004
#define BLE_GATT_CHR_F_WRITE 0x0008
#define BLE_GATT_CHR_F_NOTIFY 0x0010
#define BLE_GATT_CHR_F_INDICATE 0x0020
#define BLE_GATT_CHR_F_READ_ENC 0x0200
#define BLE_GATT_CHR_F_READ_AUTHEN 0x0400
#define BLE_GATT_CHR_F_READ_AUTHOR 0x0800
#define BLE_GATT_CHR_F_WRITE_ENC 0x1000
#define BLE_GATT_CHR_F_WRITE_AUTHEN 0x2000
#define BLE_GATT_CHR_F_WRITE_AUTHOR 0x4000

typedef enum {
    READ = BLE_GATT_CHR_F_READ,
    READ_ENC = BLE_GATT_CHR_F_READ_ENC,
    READ_AUTHEN = BLE_GATT_CHR_F_READ_AUTHEN,
    READ_AUTHOR = BLE_GATT_CHR_F_READ_AUTHOR,
    WRITE = BLE_GATT_CHR_F_WRITE,
    WRITE_NR = BLE_GATT_CHR_F_WRITE_NO_RSP,
    WRITE_ENC = BLE_GATT_CHR_F_WRITE_ENC,
    WRITE_AUTHEN = BLE_GATT_CHR_F_WRITE_AUTHEN,
    WRITE_AUTHOR = BLE_GATT_CHR_F_WRITE_AUTHOR,
    BROADCAST = BLE_GATT_CHR_F_BROADCAST,
    NOTIFY = BLE_GATT_CHR_F_NOTIFY,
    INDICATE = BLE_GATT_CHR_F_INDICATE
} NIMBLE_PROPERTY;

class NimBLEServer;
class NimBLEService;
class NimBLECharacteristic;
class NimBLEClient;
class NimBLERemoteService;
class NimBLERemoteCharacteristic;
class NimBLEScan;
class NimBLEAdvertising;
class NimBLEAdvertisedDevice;

/* ---------------------------------------------------------------- UUID */
class NimBLEUUID {
public:
    NimBLEUUID() = default;
    NimBLEUUID(const std::string& uuid);
    NimBLEUUID(const char* uuid) : NimBLEUUID(std::string(uuid ? uuid : "")) {}
    NimBLEUUID(uint16_t uuid);
    NimBLEUUID(uint32_t uuid);
    NimBLEUUID(const uint8_t* pData, size_t size);
    NimBLEUUID(uint32_t first, uint16_t second, uint16_t third, uint64_t fourth);
    uint8_t bitSize() const { return m_bits; }
    const uint8_t* getValue() const { return m_bits == 16 ? m_v : m_bits == 32 ? m_v : m_v; }
    bool equals(const NimBLEUUID& uuid) const { return *this == uuid; }
    std::string toString() const { return std::string(*this); }
    static NimBLEUUID fromString(const std::string& uuid);
    const NimBLEUUID& to128();
    const NimBLEUUID& to16();
    bool operator==(const NimBLEUUID& rhs) const;
    bool operator!=(const NimBLEUUID& rhs) const { return !(*this == rhs); }
    operator std::string() const;
    /* [nimble] the full 128 bits, least significant octet first (NimBLE's own order) */
    void full(uint8_t out[16]) const;

private:
    uint8_t m_bits = 0;
    uint8_t m_v[16] = {0};   /* 16/32: little-endian value in the first octets; 128: least significant first */
};

/* ---------------------------------------------------------------- address */
class NimBLEAddress {
public:
    NimBLEAddress() { memset(m_val, 0, 6); }
    NimBLEAddress(const uint8_t address[6], uint8_t type);   /* the octets least significant first, as NimBLE keeps them */
    NimBLEAddress(const std::string& stringAddress, uint8_t type = BLE_ADDR_PUBLIC);
    NimBLEAddress(const uint64_t& address, uint8_t type);
    bool isRpa() const { return false; }
    bool isNrpa() const { return false; }
    bool isStatic() const { return m_type == BLE_ADDR_RANDOM; }
    bool isPublic() const { return m_type == BLE_ADDR_PUBLIC; }
    bool isNull() const;
    bool equals(const NimBLEAddress& other) const { return *this == other; }
    std::string toString() const { return std::string(*this); }
    uint8_t getType() const { return m_type; }
    const uint8_t* getVal() const { return m_val; }
    const NimBLEAddress& reverseByteOrder();
    bool operator==(const NimBLEAddress& rhs) const { return memcmp(m_val, rhs.m_val, 6) == 0; }
    bool operator!=(const NimBLEAddress& rhs) const { return !(*this == rhs); }
    operator std::string() const;
    operator uint64_t() const;
    /* [nimble] the medium's order: most significant first */
    void msbFirst(uint8_t out[6]) const;
    static NimBLEAddress fromMsbFirst(const uint8_t a[6]);

private:
    uint8_t m_val[6];
    uint8_t m_type = BLE_ADDR_PUBLIC;
};

/* ---------------------------------------------------------------- a value */
class NimBLEAttValue {
public:
    NimBLEAttValue(uint16_t initLen = 20, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) : m_max(maxLen) { (void)initLen; m.push_back(0); }
    NimBLEAttValue(const uint8_t* value, uint16_t len, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) : m_max(maxLen) {
        m.push_back(0);
        setValue(value, len);
    }
    NimBLEAttValue(const char* value, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) : NimBLEAttValue((const uint8_t*)value, (uint16_t)strlen(value), maxLen) {}
    NimBLEAttValue(const std::string& s, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) : NimBLEAttValue((const uint8_t*)s.data(), (uint16_t)s.length(), maxLen) {}
    NimBLEAttValue(const std::vector<uint8_t> vec, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) : NimBLEAttValue(vec.data(), (uint16_t)vec.size(), maxLen) {}
    uint16_t max_size() const { return m_max; }
    uint16_t capacity() const { return m_max; }
    uint16_t length() const { return (uint16_t)(m.size() - 1); }
    uint16_t size() const { return length(); }
    const uint8_t* data() const { return m.data(); }
    const char* c_str() const { return (const char*)m.data(); }
    const uint8_t* begin() const { return m.data(); }
    const uint8_t* end() const { return m.data() + length(); }
    time_t getTimeStamp() const { return m_time; }
    void setTimeStamp() { m_time = time(nullptr); }
    void setTimeStamp(time_t t) { m_time = t; }
    bool setValue(const uint8_t* value, uint16_t len) {
        if (len > m_max) return false;
        m.assign(value, value + len);
        m.push_back(0);
        return true;
    }
    bool setValue(const char* s, uint16_t len = 0) { return setValue((const uint8_t*)s, len ? len : (uint16_t)strlen(s)); }
    bool setValue(const std::string& s) { return setValue((const uint8_t*)s.data(), (uint16_t)s.length()); }
    bool setValue(const String& s) { return setValue((const uint8_t*)s.c_str(), (uint16_t)s.length()); }
    bool setValue(const std::vector<uint8_t>& v) { return setValue(v.data(), (uint16_t)v.size()); }
    template <typename T>
    typename std::enable_if<std::is_arithmetic<T>::value, bool>::type setValue(const T& v) {
        return setValue(reinterpret_cast<const uint8_t*>(&v), sizeof(T));
    }
    template <typename T>
    T getValue(time_t* timestamp = nullptr, bool skipSizeCheck = false) const {
        if (timestamp) *timestamp = m_time;
        if (!skipSizeCheck && length() < sizeof(T)) return T();
        T out;
        memcpy(&out, m.data(), sizeof(T));
        return out;
    }
    const NimBLEAttValue& append(const uint8_t* value, uint16_t len) {
        m.pop_back();
        m.insert(m.end(), value, value + len);
        m.push_back(0);
        return *this;
    }
    uint8_t operator[](int pos) const { return pos >= 0 && pos < length() ? m[pos] : 0; }
    operator std::string() const { return std::string((const char*)m.data(), length()); }
    operator const uint8_t*() const { return m.data(); }
    bool operator==(const NimBLEAttValue& o) const { return length() == o.length() && memcmp(data(), o.data(), length()) == 0; }
    bool operator!=(const NimBLEAttValue& o) const { return !(*this == o); }

private:
    std::vector<uint8_t> m;   /* the bytes and a NUL after them (c_str()) */
    uint16_t m_max;
    time_t m_time = 0;
};

/* ---------------------------------------------------------------- a connection */
class NimBLEConnInfo {
public:
    NimBLEConnInfo() = default;
    NimBLEAddress getAddress() const { return m_addr; }
    NimBLEAddress getIdAddress() const { return m_addr; }
    uint16_t getConnHandle() const { return m_handle; }
    uint16_t getConnInterval() const { return 12; }        /* 15 ms in 1.25 ms units */
    uint16_t getConnTimeout() const { return 400; }        /* 4 s in 10 ms units */
    uint16_t getConnLatency() const { return 0; }
    uint16_t getMTU() const { return 23; }
    bool isMaster() const { return m_master; }
    bool isSlave() const { return !m_master; }
    bool isBonded() const { return false; }
    bool isEncrypted() const { return false; }
    bool isAuthenticated() const { return false; }
    uint8_t getSecKeySize() const { return 0; }
    std::string toString() const;

    NimBLEAddress m_addr;
    uint16_t m_handle = BLE_HS_CONN_HANDLE_NONE;
    bool m_master = false;
};

/* ---------------------------------------------------------------- the server */
class NimBLECharacteristicCallbacks {
public:
    virtual ~NimBLECharacteristicCallbacks() {}
    virtual void onRead(NimBLECharacteristic* pCharacteristic, NimBLEConnInfo& connInfo) { (void)pCharacteristic; (void)connInfo; }
    virtual void onWrite(NimBLECharacteristic* pCharacteristic, NimBLEConnInfo& connInfo) { (void)pCharacteristic; (void)connInfo; }
    virtual void onStatus(NimBLECharacteristic* pCharacteristic, int code) { (void)pCharacteristic; (void)code; }
    virtual void onStatus(NimBLECharacteristic* pCharacteristic, NimBLEConnInfo& connInfo, int code) { (void)connInfo; onStatus(pCharacteristic, code); }
    virtual void onSubscribe(NimBLECharacteristic* pCharacteristic, NimBLEConnInfo& connInfo, uint16_t subValue) {
        (void)pCharacteristic;
        (void)connInfo;
        (void)subValue;
    }
};

class NimBLEDescriptor {
public:
    NimBLEDescriptor(const NimBLEUUID& uuid, uint16_t properties = 0, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) : m_uuid(uuid), m_value(20, maxLen) { (void)properties; }
    NimBLEUUID getUUID() const { return m_uuid; }
    void setValue(const uint8_t* data, size_t size) { m_value.setValue(data, (uint16_t)size); }
    void setValue(const char* s) { m_value.setValue(s); }
    void setValue(const std::string& s) { m_value.setValue(s); }
    NimBLEAttValue getValue() const { return m_value; }
    void setCallbacks(void* callbacks) { (void)callbacks; }

private:
    NimBLEUUID m_uuid;
    NimBLEAttValue m_value;
};

class NimBLE2904 : public NimBLEDescriptor {
public:
    NimBLE2904() : NimBLEDescriptor(NimBLEUUID((uint16_t)0x2904)) {}
    void setFormat(uint8_t format) { (void)format; }
    void setExponent(int8_t exponent) { (void)exponent; }
    void setUnit(uint16_t unit) { (void)unit; }
    void setNamespace(uint8_t ns) { (void)ns; }
    void setDescription(uint16_t d) { (void)d; }
};

class NimBLECharacteristic {
public:
    NimBLECharacteristic(const char* uuid, uint16_t properties = NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN,
                         NimBLEService* pService = nullptr)
        : NimBLECharacteristic(NimBLEUUID(uuid), properties, maxLen, pService) {}
    NimBLECharacteristic(const NimBLEUUID& uuid, uint16_t properties = NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN,
                         NimBLEService* pService = nullptr);
    ~NimBLECharacteristic();
    std::string toString() const;
    NimBLEUUID getUUID() const { return m_uuid; }
    uint16_t getHandle() const { return (uint16_t)(m_handle > 0 ? m_handle : 0); }
    uint16_t getProperties() const { return m_props; }
    void setCallbacks(NimBLECharacteristicCallbacks* pCallbacks) { m_cb = pCallbacks; }
    NimBLECharacteristicCallbacks* getCallbacks() const { return m_cb; }
    NimBLEService* getService() const { return m_service; }
    void setService(NimBLEService* s) { m_service = s; }

    bool indicate(uint16_t connHandle = BLE_HS_CONN_HANDLE_NONE) const { return sendValue(nullptr, 0, false, connHandle); }
    bool indicate(const uint8_t* value, size_t length, uint16_t connHandle = BLE_HS_CONN_HANDLE_NONE) const { return sendValue(value, length, false, connHandle); }
    bool notify(uint16_t connHandle = BLE_HS_CONN_HANDLE_NONE) const { return sendValue(nullptr, 0, true, connHandle); }
    bool notify(const uint8_t* value, size_t length, uint16_t connHandle = BLE_HS_CONN_HANDLE_NONE) const { return sendValue(value, length, true, connHandle); }
    bool notify(const std::string& value, uint16_t connHandle = BLE_HS_CONN_HANDLE_NONE) const {
        return sendValue((const uint8_t*)value.data(), value.length(), true, connHandle);
    }
    template <typename T>
    typename std::enable_if<std::is_arithmetic<T>::value, bool>::type notify(const T& value, uint16_t connHandle = BLE_HS_CONN_HANDLE_NONE) const {
        return sendValue(reinterpret_cast<const uint8_t*>(&value), sizeof(T), true, connHandle);
    }

    NimBLEDescriptor* createDescriptor(const char* uuid, uint32_t properties = NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) {
        return createDescriptor(NimBLEUUID(uuid), properties, maxLen);
    }
    NimBLEDescriptor* createDescriptor(const NimBLEUUID& uuid, uint32_t properties = NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE, uint16_t maxLen = BLE_ATT_ATTR_MAX_LEN) {
        auto* d = new NimBLEDescriptor(uuid, (uint16_t)properties, maxLen);
        m_descriptors.push_back(d);
        return d;
    }
    NimBLE2904* create2904() {
        auto* d = new NimBLE2904();
        m_descriptors.push_back(d);
        return d;
    }
    void addDescriptor(NimBLEDescriptor* d) { if (d) m_descriptors.push_back(d); }

    /* NimBLELocalValueAttribute's */
    NimBLEAttValue getValue(time_t* timestamp = nullptr) const {
        if (timestamp) *timestamp = m_value.getTimeStamp();
        return m_value;
    }
    template <typename T>
    T getValue(time_t* timestamp = nullptr, bool skipSizeCheck = false) const { return m_value.getValue<T>(timestamp, skipSizeCheck); }
    size_t getLength() const { return m_value.length(); }
    void setValue(const uint8_t* data, size_t size);
    void setValue(const char* str) { setValue((const uint8_t*)str, strlen(str)); }
    void setValue(const std::string& s) { setValue((const uint8_t*)s.data(), s.length()); }
    void setValue(const String& s) { setValue((const uint8_t*)s.c_str(), s.length()); }
    void setValue(const std::vector<uint8_t>& v) { setValue(v.data(), v.size()); }
    template <typename T>
    typename std::enable_if<std::is_arithmetic<T>::value>::type setValue(const T& v) { setValue(reinterpret_cast<const uint8_t*>(&v), sizeof(T)); }

    /* [nimble] the model's */
    void rwRegister();
    void rwRead(NimBLEConnInfo& c);
    void rwWritten(const uint8_t* data, uint16_t len, NimBLEConnInfo& c);
    void rwSubscribed(bool on, NimBLEConnInfo& c);
    int m_handle = -1;

private:
    bool sendValue(const uint8_t* value, size_t length, bool isNotification, uint16_t connHandle) const;
    NimBLEUUID m_uuid;
    uint16_t m_props;
    NimBLEService* m_service;
    NimBLECharacteristicCallbacks* m_cb = nullptr;
    NimBLEAttValue m_value;
    std::vector<NimBLEDescriptor*> m_descriptors;
};

class NimBLEService {
public:
    NimBLEService(const char* uuid) : NimBLEService(NimBLEUUID(uuid)) {}
    NimBLEService(const NimBLEUUID& uuid) : m_uuid(uuid) {}
    NimBLEServer* getServer() const;
    NimBLEUUID getUUID() const { return m_uuid; }
    std::string toString() const { return "Service: uuid: " + m_uuid.toString(); }
    void dump() const {}
    bool isStarted() const { return m_started; }
    bool start() {
        m_started = true;
        return true;
    }
    NimBLECharacteristic* createCharacteristic(const char* uuid, uint32_t properties = NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE,
                                               uint16_t max_len = BLE_ATT_ATTR_MAX_LEN) {
        return createCharacteristic(NimBLEUUID(uuid), properties, max_len);
    }
    NimBLECharacteristic* createCharacteristic(const NimBLEUUID& uuid, uint32_t properties = NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::WRITE,
                                               uint16_t max_len = BLE_ATT_ATTR_MAX_LEN);
    void addCharacteristic(NimBLECharacteristic* pCharacteristic);
    NimBLECharacteristic* getCharacteristic(const char* uuid, uint16_t instanceId = 0) const { return getCharacteristic(NimBLEUUID(uuid), instanceId); }
    NimBLECharacteristic* getCharacteristic(const NimBLEUUID& uuid, uint16_t instanceId = 0) const;
    const std::vector<NimBLECharacteristic*>& getCharacteristics() const { return m_chars; }

private:
    NimBLEUUID m_uuid;
    bool m_started = false;
    std::vector<NimBLECharacteristic*> m_chars;
};

class NimBLEServerCallbacks {
public:
    virtual ~NimBLEServerCallbacks() {}
    virtual void onConnect(NimBLEServer* pServer, NimBLEConnInfo& connInfo) { (void)pServer; (void)connInfo; }
    virtual void onDisconnect(NimBLEServer* pServer, NimBLEConnInfo& connInfo, int reason) { (void)pServer; (void)connInfo; (void)reason; }
    virtual void onMTUChange(uint16_t MTU, NimBLEConnInfo& connInfo) { (void)MTU; (void)connInfo; }
    virtual uint32_t onPassKeyDisplay() { return 123456; }
    virtual void onPassKeyEntry(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onConfirmPassKey(NimBLEConnInfo& connInfo, uint32_t pin) { (void)connInfo; (void)pin; }
    virtual void onAuthenticationComplete(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onIdentity(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onConnParamsUpdate(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onPhyUpdate(NimBLEConnInfo& connInfo, uint8_t txPhy, uint8_t rxPhy) { (void)connInfo; (void)txPhy; (void)rxPhy; }
};

class NimBLEServer {
public:
    bool start();
    uint8_t getConnectedCount() const;
    bool disconnect(uint16_t connHandle, uint8_t reason = BLE_ERR_REM_USER_CONN_TERM) const;
    bool disconnect(const NimBLEConnInfo& connInfo, uint8_t reason = BLE_ERR_REM_USER_CONN_TERM) const { return disconnect(connInfo.getConnHandle(), reason); }
    void setCallbacks(NimBLEServerCallbacks* pCallbacks, bool deleteCallbacks = true) {
        (void)deleteCallbacks;
        m_cb = pCallbacks;
    }
    void updateConnParams(uint16_t connHandle, uint16_t minInterval, uint16_t maxInterval, uint16_t latency, uint16_t timeout) const {
        (void)connHandle; (void)minInterval; (void)maxInterval; (void)latency; (void)timeout;
    }
    NimBLEService* createService(const char* uuid) { return createService(NimBLEUUID(uuid)); }
    NimBLEService* createService(const NimBLEUUID& uuid);
    NimBLEService* getServiceByUUID(const char* uuid, uint16_t instanceId = 0) const { return getServiceByUUID(NimBLEUUID(uuid), instanceId); }
    NimBLEService* getServiceByUUID(const NimBLEUUID& uuid, uint16_t instanceId = 0) const;
    void addService(NimBLEService* service);
    uint16_t getPeerMTU(uint16_t connHandle) const { (void)connHandle; return 23; }
    std::vector<uint16_t> getPeerDevices() const { return m_peers; }
    NimBLEConnInfo getPeerInfo(uint8_t index) const;
    NimBLEConnInfo getPeerInfo(const NimBLEAddress& address) const;
    NimBLEConnInfo getPeerInfoByHandle(uint16_t connHandle) const;
    void advertiseOnDisconnect(bool enable) { m_advertiseOnDisconnect = enable; }
    NimBLEAdvertising* getAdvertising() const;
    bool startAdvertising(uint32_t duration = 0) const;
    bool stopAdvertising() const;

    /* [nimble] the model's */
    NimBLEServerCallbacks* m_cb = nullptr;
    std::vector<uint16_t> m_peers;
    std::vector<NimBLEConnInfo> m_peerInfo;
    std::vector<NimBLEService*> m_services;
    bool m_advertiseOnDisconnect = false;
    bool m_started = false;
};

/* ---------------------------------------------------------------- advertising */
class NimBLEAdvertisementData {
public:
    bool addData(const uint8_t* data, size_t length);
    bool addData(const std::vector<uint8_t>& data) { return addData(data.data(), data.size()); }
    bool setAppearance(uint16_t appearance);
    bool setFlags(uint8_t flag);
    bool addTxPower();
    bool setPreferredParams(uint16_t minInterval, uint16_t maxInterval);
    bool addServiceUUID(const NimBLEUUID& serviceUUID);
    bool addServiceUUID(const char* serviceUUID) { return addServiceUUID(NimBLEUUID(serviceUUID)); }
    bool removeServiceUUID(const NimBLEUUID& serviceUUID);
    bool removeServiceUUID(const char* serviceUUID) { return removeServiceUUID(NimBLEUUID(serviceUUID)); }
    bool removeServices();
    bool setManufacturerData(const uint8_t* data, size_t length);
    bool setManufacturerData(const std::string& data) { return setManufacturerData((const uint8_t*)data.data(), data.length()); }
    bool setManufacturerData(const std::vector<uint8_t>& data) { return setManufacturerData(data.data(), data.size()); }
    bool setURI(const std::string& uri);
    bool setName(const std::string& name, bool isComplete = true);
    bool setShortName(const std::string& name) { return setName(name, false); }
    bool setCompleteServices(const NimBLEUUID& uuid);
    bool setPartialServices(const NimBLEUUID& uuid);
    bool setServiceData(const NimBLEUUID& uuid, const uint8_t* data, size_t length);
    bool setServiceData(const NimBLEUUID& uuid, const std::string& data) { return setServiceData(uuid, (const uint8_t*)data.data(), data.length()); }
    bool setServiceData(const NimBLEUUID& uuid, const std::vector<uint8_t>& data) { return setServiceData(uuid, data.data(), data.size()); }
    bool removeData(uint8_t type);
    void clearData() { m_payload.clear(); }
    int getDataLocation(uint8_t type) const;
    std::string toString() const;
    std::vector<uint8_t> getPayload() const { return m_payload; }

private:
    bool setServices(bool complete, uint8_t size, const std::vector<NimBLEUUID>& uuids);
    std::vector<uint8_t> m_payload;
};

typedef std::function<void(NimBLEAdvertising*)> advCompleteCB_t;

class NimBLEAdvertising {
public:
    NimBLEAdvertising();
    bool start(uint32_t duration = 0, const NimBLEAddress* dirAddr = nullptr);
    void setAdvertisingCompleteCallback(advCompleteCB_t callback) { m_cb = callback; }
    bool stop();
    bool setConnectableMode(uint8_t mode) { m_connectable = mode != 0; return true; }
    bool setDiscoverableMode(uint8_t mode);
    bool reset();
    bool isAdvertising() { return m_on; }
    void setScanFilter(bool scanRequestWhitelistOnly, bool connectWhitelistOnly) { (void)scanRequestWhitelistOnly; (void)connectWhitelistOnly; }
    void enableScanResponse(bool enable) { m_scanResp = enable; refresh(); }
    void setAdvertisingInterval(uint16_t interval) { m_min = m_max = interval; }
    void setMaxInterval(uint16_t maxInterval) { m_max = maxInterval; }
    void setMinInterval(uint16_t minInterval) { m_min = minInterval; }
    bool setAdvertisementData(const NimBLEAdvertisementData& d) { m_adv = d; return refresh(); }
    bool setScanResponseData(const NimBLEAdvertisementData& d) { m_scan = d; m_scanResp = true; return refresh(); }
    const NimBLEAdvertisementData& getAdvertisementData() { return m_adv; }
    const NimBLEAdvertisementData& getScanData() { return m_scan; }
    void clearData() { m_adv.clearData(); m_scan.clearData(); }
    bool refreshAdvertisingData() { return refresh(); }
    bool addServiceUUID(const NimBLEUUID& serviceUUID) { return m_adv.addServiceUUID(serviceUUID) && refresh(); }
    bool addServiceUUID(const char* serviceUUID) { return addServiceUUID(NimBLEUUID(serviceUUID)); }
    bool removeServiceUUID(const NimBLEUUID& serviceUUID) { return m_adv.removeServiceUUID(serviceUUID) && refresh(); }
    bool removeServiceUUID(const char* serviceUUID) { return removeServiceUUID(NimBLEUUID(serviceUUID)); }
    bool removeServices() { return m_adv.removeServices() && refresh(); }
    bool setAppearance(uint16_t appearance) { return m_adv.setAppearance(appearance) && refresh(); }
    bool setPreferredParams(uint16_t minInterval, uint16_t maxInterval) { return m_adv.setPreferredParams(minInterval, maxInterval) && refresh(); }
    bool addTxPower() { return m_adv.addTxPower() && refresh(); }
    bool setName(const std::string& name) { return m_adv.setName(name) && refresh(); }
    bool setManufacturerData(const uint8_t* data, size_t length) { return m_adv.setManufacturerData(data, length) && refresh(); }
    bool setManufacturerData(const std::string& data) { return m_adv.setManufacturerData(data) && refresh(); }
    bool setManufacturerData(const std::vector<uint8_t>& data) { return m_adv.setManufacturerData(data) && refresh(); }
    bool setURI(const std::string& uri) { return m_adv.setURI(uri) && refresh(); }
    bool setServiceData(const NimBLEUUID& uuid, const uint8_t* data, size_t length) { return m_adv.setServiceData(uuid, data, length) && refresh(); }
    bool setServiceData(const NimBLEUUID& uuid, const std::string& data) { return m_adv.setServiceData(uuid, data) && refresh(); }
    bool setServiceData(const NimBLEUUID& uuid, const std::vector<uint8_t>& data) { return m_adv.setServiceData(uuid, data) && refresh(); }

    /* [nimble] the model's */
    bool refresh();
    void rwStopped(bool byConnection);
    void rwTimeout();
    uint64_t m_until = 0;   /* a start(duration)'s end (ns), 0 forever */

private:
    NimBLEAdvertisementData m_adv, m_scan;
    advCompleteCB_t m_cb;
    uint16_t m_min = 0, m_max = 0;
    bool m_scanResp = false, m_on = false, m_connectable = true;
};

/* ---------------------------------------------------------------- scanning */
class NimBLEAdvertisedDevice {
public:
    NimBLEAdvertisedDevice() = default;
    uint8_t getAdvType() const { return m_advType; }
    uint8_t getAdvFlags() const;
    uint16_t getAppearance() const;
    uint16_t getAdvInterval() const;
    uint16_t getMinInterval() const;
    uint16_t getMaxInterval() const;
    uint8_t getManufacturerDataCount() const { return (uint8_t)count(0xFF); }
    const NimBLEAddress& getAddress() const { return m_address; }
    std::string getManufacturerData(uint8_t index = 0) const { return payloadOf(0xFF, index); }
    std::string getURI() const { return payloadOf(0x24, 0); }
    std::string getPayloadByType(uint16_t type, uint8_t index = 0) const { return payloadOf((uint8_t)type, index); }
    std::string getName() const;
    int8_t getRSSI() const { return m_rssi; }
    NimBLEScan* getScan() const;
    uint8_t getServiceDataCount() const;
    std::string getServiceData(uint8_t index = 0) const;
    std::string getServiceData(const NimBLEUUID& uuid) const;
    NimBLEUUID getServiceDataUUID(uint8_t index = 0) const;
    NimBLEUUID getServiceUUID(uint8_t index = 0) const;
    uint8_t getServiceUUIDCount() const;
    NimBLEAddress getTargetAddress(uint8_t index = 0) const { (void)index; return NimBLEAddress(); }
    uint8_t getTargetAddressCount() const { return 0; }
    int8_t getTXPower() const;
    uint16_t getAdvLength() const { return (uint16_t)m_payload.size(); }
    uint8_t getAddressType() const { return m_address.getType(); }
    bool isAdvertisingService(const NimBLEUUID& uuid) const;
    bool haveAppearance() const { return count(0x19) > 0; }
    bool haveManufacturerData() const { return count(0xFF) > 0; }
    bool haveName() const { return count(0x08) > 0 || count(0x09) > 0; }
    bool haveServiceData() const { return getServiceDataCount() > 0; }
    bool haveServiceUUID() const { return getServiceUUIDCount() > 0; }
    bool haveTXPower() const { return count(0x0A) > 0; }
    bool haveConnParams() const { return count(0x12) > 0; }
    bool haveAdvInterval() const { return count(0x1A) > 0; }
    bool haveTargetAddress() const { return false; }
    bool haveURI() const { return count(0x24) > 0; }
    bool haveType(uint16_t type) const { return count((uint8_t)type) > 0; }
    std::string toString() const;
    bool isConnectable() const { return m_advType == 0; }
    bool isScannable() const { return m_advType == 0 || m_advType == 2; }
    bool isLegacyAdvertisement() const { return true; }
    operator NimBLEAddress() const { return m_address; }
    const std::vector<uint8_t>& getPayload() const { return m_payload; }
    template <typename T>
    T getManufacturerData(bool skipSizeCheck = false) const {
        std::string data = getManufacturerData();
        if (!skipSizeCheck && data.size() < sizeof(T)) return T();
        T out;
        memcpy(&out, data.data(), sizeof(T));
        return out;
    }

    /* [nimble] the model's */
    int count(uint8_t type) const;
    std::string payloadOf(uint8_t type, uint8_t index) const;
    NimBLEAddress m_address;
    uint8_t m_advType = 0;   /* 0 ADV_IND, 2 ADV_SCAN_IND, 3 ADV_NONCONN_IND */
    int8_t m_rssi = 0;
    std::vector<uint8_t> m_payload;   /* the advertisement, then its scan response */
    bool m_haveResponse = false;
};

class NimBLEScanResults {
public:
    void dump() const {}
    int getCount() const { return (int)m_devices.size(); }
    const NimBLEAdvertisedDevice* getDevice(uint32_t idx) const { return idx < m_devices.size() ? m_devices[idx] : nullptr; }
    const NimBLEAdvertisedDevice* getDevice(const NimBLEAddress& address) const {
        for (auto* d : m_devices)
            if (d->getAddress() == address) return d;
        return nullptr;
    }
    std::vector<NimBLEAdvertisedDevice*>::const_iterator begin() const { return m_devices.begin(); }
    std::vector<NimBLEAdvertisedDevice*>::const_iterator end() const { return m_devices.end(); }

    std::vector<NimBLEAdvertisedDevice*> m_devices;
};

class NimBLEScanCallbacks {
public:
    virtual ~NimBLEScanCallbacks() {}
    virtual void onDiscovered(const NimBLEAdvertisedDevice* advertisedDevice) { (void)advertisedDevice; }
    virtual void onResult(const NimBLEAdvertisedDevice* advertisedDevice) { (void)advertisedDevice; }
    virtual void onScanEnd(const NimBLEScanResults& scanResults, int reason) { (void)scanResults; (void)reason; }
};

class NimBLEScan {
public:
    bool start(uint32_t duration, bool isContinue = false, bool restart = true);
    bool isScanning() { return m_scanning; }
    void setScanCallbacks(NimBLEScanCallbacks* pScanCallbacks, bool wantDuplicates = false) {
        m_cb = pScanCallbacks;
        m_wantDuplicates = wantDuplicates;
    }
    void setActiveScan(bool active) { m_active = active; }
    void setInterval(uint16_t intervalMs) { m_interval = intervalMs; }
    void setWindow(uint16_t windowMs) { m_window = windowMs; }
    void setDuplicateFilter(uint8_t enabled) { m_dupFilter = enabled != 0; }
    void setLimitedOnly(bool enabled) { (void)enabled; }
    void setFilterPolicy(uint8_t filter) { (void)filter; }
    bool stop();
    void clearResults();
    NimBLEScanResults getResults() { return m_results; }
    NimBLEScanResults getResults(uint32_t duration, bool is_continue = false);
    void setMaxResults(uint8_t maxResults) { m_max = maxResults; }
    void erase(const NimBLEAddress& address);
    void erase(const NimBLEAdvertisedDevice* device) { if (device) erase(device->getAddress()); }
    void setScanResponseTimeout(uint32_t timeoutMs) { (void)timeoutMs; }

    /* [nimble] the model's */
    void rwPoll(uint64_t now);
    NimBLEScanCallbacks* m_cb = nullptr;
    NimBLEScanResults m_results;
    bool m_scanning = false, m_active = false, m_wantDuplicates = false, m_dupFilter = true;
    uint16_t m_interval = 0, m_window = 0;   /* ms; 0: NimBLE's 30 ms */
    uint8_t m_max = 0xFF;
    uint64_t m_start = 0, m_last = 0, m_end = 0;   /* ns; m_end 0: forever */
    bool m_waiting = false;

private:
    void slice(uint64_t from, uint64_t to);
};

/* ---------------------------------------------------------------- the client */
class NimBLERemoteCharacteristic {
public:
    typedef std::function<void(NimBLERemoteCharacteristic* pBLERemoteCharacteristic, uint8_t* pData, size_t length, bool isNotify)> notify_callback;
    std::string toString() const;
    const NimBLERemoteService* getRemoteService() const { return m_service; }
    bool canBroadcast() const { return (m_props & BLE_GATT_CHR_F_BROADCAST) != 0; }
    bool canRead() const { return (m_props & BLE_GATT_CHR_F_READ) != 0; }
    bool canWriteNoResponse() const { return (m_props & BLE_GATT_CHR_F_WRITE_NO_RSP) != 0; }
    bool canWrite() const { return (m_props & BLE_GATT_CHR_F_WRITE) != 0; }
    bool canNotify() const { return (m_props & BLE_GATT_CHR_F_NOTIFY) != 0; }
    bool canIndicate() const { return (m_props & BLE_GATT_CHR_F_INDICATE) != 0; }
    bool canWriteSigned() const { return false; }
    bool hasExtendedProps() const { return false; }
    NimBLEClient* getClient() const;
    NimBLEUUID getUUID() const { return m_uuid; }
    uint16_t getHandle() const { return m_handle; }
    bool subscribe(bool notifications = true, const notify_callback notifyCallback = nullptr, bool response = true);
    bool unsubscribe(bool response = true);

    NimBLEAttValue readValue(time_t* timestamp = nullptr);
    template <typename T>
    T readValue(time_t* timestamp = nullptr, bool skipSizeCheck = false) {
        readValue();
        return m_value.getValue<T>(timestamp, skipSizeCheck);
    }
    NimBLEAttValue getValue(time_t* timestamp = nullptr) const {
        if (timestamp) *timestamp = m_value.getTimeStamp();
        return m_value;
    }
    template <typename T>
    T getValue(time_t* timestamp = nullptr, bool skipSizeCheck = false) const { return m_value.getValue<T>(timestamp, skipSizeCheck); }
    bool writeValue(const uint8_t* data, size_t length, bool response = false);
    bool writeValue(const char* str, size_t length = 0, bool response = false) {
        return writeValue(reinterpret_cast<const uint8_t*>(str), length ? length : strlen(str), response);
    }
    bool writeValue(const std::string& s, bool response = false) { return writeValue((const uint8_t*)s.data(), s.length(), response); }
    bool writeValue(const String& s, bool response = false) { return writeValue((const uint8_t*)s.c_str(), s.length(), response); }
    bool writeValue(const std::vector<uint8_t>& v, bool response = false) { return writeValue(v.data(), v.size(), response); }
    template <typename T>
    typename std::enable_if<std::is_arithmetic<T>::value, bool>::type writeValue(const T& v, bool response = false) {
        return writeValue(reinterpret_cast<const uint8_t*>(&v), sizeof(T), response);
    }

    /* [nimble] the model's */
    NimBLERemoteService* m_service = nullptr;
    NimBLEUUID m_uuid;
    uint16_t m_handle = 0;
    uint16_t m_props = 0;
    NimBLEAttValue m_value;
    notify_callback m_notify;
    bool m_listening = false;
};

class NimBLERemoteService {
public:
    NimBLERemoteCharacteristic* getCharacteristic(const char* uuid) { return getCharacteristic(NimBLEUUID(uuid)); }
    NimBLERemoteCharacteristic* getCharacteristic(const NimBLEUUID& uuid);
    const std::vector<NimBLERemoteCharacteristic*>& getCharacteristics(bool refresh = false);
    NimBLEClient* getClient() const { return m_client; }
    NimBLEUUID getUUID() const { return m_uuid; }
    NimBLEAttValue getValue(const NimBLEUUID& characteristicUuid);
    bool setValue(const NimBLEUUID& characteristicUuid, const NimBLEAttValue& value);
    std::string toString() const { return "Service: uuid: " + m_uuid.toString(); }
    std::vector<NimBLERemoteCharacteristic*>::iterator begin() { return m_chars.begin(); }
    std::vector<NimBLERemoteCharacteristic*>::iterator end() { return m_chars.end(); }

    /* [nimble] the model's */
    NimBLEClient* m_client = nullptr;
    NimBLEUUID m_uuid;
    std::vector<NimBLERemoteCharacteristic*> m_chars;
    bool m_all = false;
};

class NimBLEClientCallbacks {
public:
    virtual ~NimBLEClientCallbacks() {}
    virtual void onConnect(NimBLEClient* pClient) { (void)pClient; }
    virtual void onConnectFail(NimBLEClient* pClient, int reason) { (void)pClient; (void)reason; }
    virtual void onDisconnect(NimBLEClient* pClient, int reason) { (void)pClient; (void)reason; }
    virtual bool onConnParamsUpdateRequest(NimBLEClient* pClient, const void* params) { (void)pClient; (void)params; return true; }
    virtual void onPassKeyEntry(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onAuthenticationComplete(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onConfirmPasskey(NimBLEConnInfo& connInfo, uint32_t pin) { (void)connInfo; (void)pin; }
    virtual void onIdentity(NimBLEConnInfo& connInfo) { (void)connInfo; }
    virtual void onMTUChange(NimBLEClient* pClient, uint16_t MTU) { (void)pClient; (void)MTU; }
    virtual void onPhyUpdate(NimBLEClient* pClient, uint8_t txPhy, uint8_t rxPhy) { (void)pClient; (void)txPhy; (void)rxPhy; }
};

class NimBLEClient {
public:
    bool connect(const NimBLEAdvertisedDevice* device, bool deleteAttributes = true, bool asyncConnect = false, bool exchangeMTU = true);
    bool connect(const NimBLEAddress& address, bool deleteAttributes = true, bool asyncConnect = false, bool exchangeMTU = true);
    bool connect(bool deleteAttributes = true, bool asyncConnect = false, bool exchangeMTU = true) {
        return connect(m_peer, deleteAttributes, asyncConnect, exchangeMTU);
    }
    bool disconnect(uint8_t reason = BLE_ERR_REM_USER_CONN_TERM);
    bool cancelConnect() const { return true; }
    void setConnectRetries(uint8_t numRetries) { (void)numRetries; }
    void setSelfDelete(bool deleteOnDisconnect, bool deleteOnConnectFail) { (void)deleteOnDisconnect; (void)deleteOnConnectFail; }
    NimBLEAddress getPeerAddress() const { return m_peer; }
    bool setPeerAddress(const NimBLEAddress& address) {
        m_peer = address;
        return true;
    }
    int getRssi() const;
    bool isConnected() const { return m_conn > 0; }
    void setClientCallbacks(NimBLEClientCallbacks* pClientCallbacks, bool deleteCallbacks = true) {
        (void)deleteCallbacks;
        m_cb = pClientCallbacks;
    }
    std::string toString() const;
    uint16_t getConnHandle() const { return m_conn > 0 ? (uint16_t)m_conn : BLE_HS_CONN_HANDLE_NONE; }
    uint16_t getMTU() const { return 23; }
    bool exchangeMTU() { return isConnected(); }
    bool secureConnection(bool async = false) const { (void)async; return false; }
    void setConnectTimeout(uint32_t timeout) { m_timeoutMs = timeout; }
    bool setDataLen(uint16_t txOctets) { (void)txOctets; return true; }
    bool discoverAttributes();
    NimBLEConnInfo getConnInfo() const;
    int getLastError() const { return m_lastError; }
    bool updateConnParams(uint16_t minInterval, uint16_t maxInterval, uint16_t latency, uint16_t timeout) {
        (void)minInterval; (void)maxInterval; (void)latency; (void)timeout;
        return isConnected();
    }
    void setConnectionParams(uint16_t minInterval, uint16_t maxInterval, uint16_t latency, uint16_t timeout, uint16_t scanInterval = 16, uint16_t scanWindow = 16) {
        (void)minInterval; (void)maxInterval; (void)latency; (void)timeout; (void)scanInterval; (void)scanWindow;
    }
    const std::vector<NimBLERemoteService*>& getServices(bool refresh = false);
    std::vector<NimBLERemoteService*>::iterator begin() { return m_services.begin(); }
    std::vector<NimBLERemoteService*>::iterator end() { return m_services.end(); }
    NimBLERemoteCharacteristic* getCharacteristic(uint16_t handle);
    NimBLERemoteService* getService(const char* uuid) { return getService(NimBLEUUID(uuid)); }
    NimBLERemoteService* getService(const NimBLEUUID& uuid);
    void deleteServices();
    size_t deleteService(const NimBLEUUID& uuid);
    NimBLEAttValue getValue(const NimBLEUUID& serviceUUID, const NimBLEUUID& characteristicUUID);
    bool setValue(const NimBLEUUID& serviceUUID, const NimBLEUUID& characteristicUUID, const NimBLEAttValue& value, bool response = false);

    /* [nimble] the model's */
    NimBLEClient(const NimBLEAddress& peer) : m_peer(peer) {}
    NimBLEAddress m_peer;
    int m_conn = 0;
    NimBLEClientCallbacks* m_cb = nullptr;
    std::vector<NimBLERemoteService*> m_services;
    uint32_t m_timeoutMs = 30000;
    int m_lastError = 0;
    int8_t m_rssi = -127;
    bool rwTable(std::vector<std::pair<std::string, std::pair<std::string, std::pair<int, uint32_t>>>>& out);
};

/* ---------------------------------------------------------------- the device */
enum class NimBLETxPowerType { All = 0, Advertise = 1, Scan = 2, Connection = 3 };

class NimBLEDeviceCallbacks {
public:
    virtual ~NimBLEDeviceCallbacks() {}
};

class NimBLEDevice {
public:
    static bool init(const std::string& deviceName);
    static bool deinit(bool clearAll = false);
    static bool setDeviceName(const std::string& deviceName);
    static bool isInitialized();
    static NimBLEAddress getAddress();
    static std::string toString();
    static const char* getVersion() { return "NimBLE-Arduino 2.6.0 (RobotWin)"; }
    static bool whiteListAdd(const NimBLEAddress& address) { (void)address; return true; }
    static bool whiteListRemove(const NimBLEAddress& address) { (void)address; return true; }
    static bool onWhiteList(const NimBLEAddress& address) { (void)address; return false; }
    static size_t getWhiteListCount() { return 0; }
    static bool setOwnAddrType(uint8_t type) { (void)type; return true; }
    static void setScanDuplicateCacheSize(uint16_t cacheSize) { (void)cacheSize; }
    static void setScanFilterMode(uint8_t type) { (void)type; }
    static void setSecurityAuth(bool bonding, bool mitm, bool sc) { (void)bonding; (void)mitm; (void)sc; }
    static void setSecurityAuth(uint8_t auth) { (void)auth; }
    static void setSecurityIOCap(uint8_t iocap) { (void)iocap; }
    static void setSecurityInitKey(uint8_t initKey) { (void)initKey; }
    static void setSecurityRespKey(uint8_t respKey) { (void)respKey; }
    static void setSecurityPasskey(uint32_t passKey) { (void)passKey; }
    static uint32_t getSecurityPasskey() { return 123456; }
    static bool startSecurity(uint16_t connHandle, int* rcPtr = nullptr) { (void)connHandle; if (rcPtr) *rcPtr = 0; return false; }
    static bool setMTU(uint16_t mtu);
    static uint16_t getMTU();
    static int getPower(NimBLETxPowerType type = NimBLETxPowerType::All) { (void)type; return 3; }
    static bool setPower(int8_t dbm, NimBLETxPowerType type = NimBLETxPowerType::All) { (void)dbm; (void)type; return true; }
    static NimBLEScan* getScan();
    static NimBLEServer* createServer();
    static NimBLEServer* getServer();
    static NimBLEAdvertising* getAdvertising();
    static bool startAdvertising(uint32_t duration = 0);
    static bool stopAdvertising();
    static NimBLEClient* createClient();
    static NimBLEClient* createClient(const NimBLEAddress& peerAddress);
    static bool deleteClient(NimBLEClient* pClient);
    static NimBLEClient* getClientByHandle(uint16_t connHandle);
    static NimBLEClient* getClientByPeerAddress(const NimBLEAddress& peerAddress);
    static NimBLEClient* getDisconnectedClient();
    static size_t getCreatedClientCount();
    static std::vector<NimBLEClient*> getConnectedClients();
};
