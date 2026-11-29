#pragma once
/*
 * [spp] BluetoothSerial: Bluetooth Classic's Serial Port Profile on the world's radio (Sandbox/Radio/RadioMedium.Spp.cs).
 * A slave (begin(name)) is discoverable under its name and takes one client; a master (begin(name, true)) connects by
 * name after an inquiry (1.28 s; it gives up after 10.24 s) or by address after a page. Bytes arrive in order a connection
 * event and their air time later; out of range for the supervision timeout the link drops. The SPP events reach a
 * callback from the Bluetooth task, as the IDF's do.
 */
#include "Arduino.h"
#include "Stream.h"
#include <functional>

#ifndef CONFIG_BT_ENABLED
#define CONFIG_BT_ENABLED 1
#endif
#ifndef CONFIG_BLUEDROID_ENABLED
#define CONFIG_BLUEDROID_ENABLED 1
#endif
#ifndef CONFIG_BT_SPP_ENABLED
#define CONFIG_BT_SPP_ENABLED 1
#endif
#ifndef CONFIG_CLASSIC_BT_ENABLED
#define CONFIG_CLASSIC_BT_ENABLED 1
#endif

typedef uint8_t esp_bd_addr_t[6];

/* esp_spp_api.h's events (their values) and the parts of the parameter union sketches read */
typedef enum {
    ESP_SPP_INIT_EVT = 0,
    ESP_SPP_UNINIT_EVT = 1,
    ESP_SPP_DISCOVERY_COMP_EVT = 8,
    ESP_SPP_OPEN_EVT = 26,
    ESP_SPP_CLOSE_EVT = 27,
    ESP_SPP_START_EVT = 28,
    ESP_SPP_CL_INIT_EVT = 29,
    ESP_SPP_DATA_IND_EVT = 30,
    ESP_SPP_CONG_EVT = 31,
    ESP_SPP_WRITE_EVT = 33,
    ESP_SPP_SRV_OPEN_EVT = 34,
    ESP_SPP_SRV_STOP_EVT = 35,
} esp_spp_cb_event_t;

typedef union {
    struct { int status; uint32_t handle; esp_bd_addr_t rem_bda; } open;
    struct { int status; uint32_t handle; uint32_t new_listen_handle; esp_bd_addr_t rem_bda; } srv_open;
    struct { int status; uint32_t port_status; uint32_t handle; bool async; } close;
    struct { int status; uint32_t handle; uint16_t len; uint8_t* data; } data_ind;
    struct { int status; uint32_t handle; int len; bool cong; } write;
} esp_spp_cb_param_t;

typedef void (*esp_spp_cb_t)(esp_spp_cb_event_t event, esp_spp_cb_param_t* param);
typedef std::function<void(const uint8_t* buffer, size_t size)> BluetoothSerialDataCb;

class BTAddress {
public:
    BTAddress() { memset(_a, 0, 6); }
    explicit BTAddress(const uint8_t* a) { memcpy(_a, a, 6); }
    explicit BTAddress(const String& text);
    const uint8_t* getNative() const { return _a; }
    String toString(bool capital = false) const;
    bool equals(const BTAddress& o) const { return memcmp(_a, o._a, 6) == 0; }
private:
    uint8_t _a[6];
};

class BluetoothSerial : public Stream {
public:
    BluetoothSerial();
    ~BluetoothSerial();
    bool begin(String localName = String(), bool isMaster = false, bool disableBLE = false);
    bool begin(unsigned long baud) { (void)baud; return begin(String()); }   /* the old signature some sketches use */
    void end();
    int available() override;
    int peek() override;
    int read() override;
    size_t write(uint8_t c) override;
    size_t write(const uint8_t* buffer, size_t size) override;
    using Print::write;
    void flush() override;
    bool hasClient();
    bool connected(int timeout = 0);
    bool isReady(bool checkMaster = false, int timeout = 0);
    bool connect(String remoteName);
    bool connect(uint8_t remoteAddress[], int channel = 0, int sec_mask = 0, int role = 0);
    bool connect(const BTAddress& remoteAddress, int channel = 0, int sec_mask = 0, int role = 0) { return connect((uint8_t*)remoteAddress.getNative(), channel, sec_mask, role); }
    bool connect();
    bool disconnect();
    bool unpairDevice(uint8_t remoteAddress[]) { (void)remoteAddress; return true; }
    void onData(BluetoothSerialDataCb cb) { _onData = cb; }
    int register_callback(esp_spp_cb_t callback) { _cb = callback; return 0; }
    /* [spp] the PIN a legacy pairing (a module that asks one) is answered with; without one Bluedroid answers none */
    void setPin(const char* pin) { setPin(pin, pin ? (uint8_t)strlen(pin) : (uint8_t)0); }
    bool setPin(const char* pin, uint8_t len);
    void enableSSP() {}
    void enableSSP(bool inputCapability, bool outputCapability) { (void)inputCapability; (void)outputCapability; }
    void disableSSP() {}
    bool setDeviceName(const char* name) { (void)name; return true; }
    void getBtAddress(uint8_t* mac) { memcpy(mac, _mac, 6); }
    BTAddress getBtAddressObject() { return BTAddress(_mac); }
    String getBtAddressString() { return BTAddress(_mac).toString(true); }
    void memrelease() {}

    /* the Bluetooth task's work: events, then what arrived (the data callback, the receive buffer) */
    void service();

private:
    void pull();
    void closed();
    bool _started = false, _master = false;
    int _conn = 0;
    String _remoteName;
    uint8_t _remote[6] = {0};
    bool _haveRemote = false;
    uint8_t _mac[6] = {0};
    uint8_t _rx[2048];
    int _head = 0, _count = 0;
    esp_spp_cb_t _cb = nullptr;
    BluetoothSerialDataCb _onData;
};
