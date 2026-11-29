#pragma once
/*
 * [pico-w] Arduino-Pico's BTstackLib: Bluetooth LE on a Pico W's CYW43439 with BTstack's GATT client and ATT server, here on
 * the world's radio (Sandbox/Radio/RadioMedium.cs) as an ESP32's BLE is. The classes, callbacks and their order are the
 * library's (libraries/BTstackLib/src/BTstackLib.cpp), and what lies under them is BTstack's own behaviour:
 *
 *  - setup(name) advertises flags 0x02 and the complete name every 30 ms (0x0030), connectable; startAdvertising() turns it
 *    on, a connection stops it and a disconnection brings it back. setAdvData / setScanData / iBeaconConfigure replace it.
 *  - bleStartScanning() scans actively with BTstack's defaults: a 30 ms window every 300 ms; every advertisement heard and,
 *    for one that answers scan requests, its scan response are reported, each on its own (no duplicate filter).
 *  - The GATT client does one thing at a time: a call while one is running returns GATT_CLIENT_IN_WRONG_STATE. The first
 *    request of a connection is preceded by BTstack's MTU exchange; the MTU stays ATT's default 23 (the peer's default), so
 *    a read returns at most 22 bytes and a write takes at most 20. Each ATT request and its response take a connection
 *    interval (15 ms); discovery takes one per response (one 128-bit or three 16-bit entries each) and a last one that
 *    finds nothing more, a CCCD write two (its handle is found first). Results are reported while the client is still busy,
 *    then it is ready and the query's completion follows, both as gatt_client reports them.
 *  - writeCharacteristicWithoutResponse() takes one of the controller's 8 ACL buffers (the BCM4343x family reports 1021:8);
 *    they come back at each connection event. With none free it returns GATT_CLIENT_BUSY.
 *  - The ATT server: addGATTCharacteristicDynamic()'s values are asked from setGATTCharacteristicRead() (first with no buffer
 *    for the length, then with MTU − 1 bytes), writes go to setGATTCharacteristicWrite(), and so do a client's writes to a
 *    characteristic's CCCD (its value handle + 1, {1, 0} for notifications). A fixed value (addGATTCharacteristic) is read
 *    as it is and can not be written. att_server_notify() (ble/att_server.h) sends a notification.
 *  - The callbacks run from BTstack's context, apart from loop() (Arduino-Pico's async context), every 2 ms.
 */
#include <stdint.h>
#include <stddef.h>

typedef uint16_t hci_con_handle_t;
typedef uint8_t bd_addr_t[6];

#define LE_ADVERTISING_DATA_SIZE 31
#define ATT_DEFAULT_MTU 23

/* ATT's characteristic properties (BTstack's bluetooth.h), and BTstack's own extension */
#define ATT_PROPERTY_BROADCAST 0x01
#define ATT_PROPERTY_READ 0x02
#define ATT_PROPERTY_WRITE_WITHOUT_RESPONSE 0x04
#define ATT_PROPERTY_WRITE 0x08
#define ATT_PROPERTY_NOTIFY 0x10
#define ATT_PROPERTY_INDICATE 0x20
#define ATT_PROPERTY_AUTHENTICATED_SIGNED_WRITE 0x40
#define ATT_PROPERTY_EXTENDED_PROPERTIES 0x80
#define ATT_PROPERTY_DYNAMIC 0x100
#define ATT_PROPERTY_UUID128 0x200

/* BTstack's status codes */
#define ERROR_CODE_SUCCESS 0x00
#define ERROR_CODE_UNKNOWN_CONNECTION_IDENTIFIER 0x02
#define ERROR_CODE_COMMAND_DISALLOWED 0x0C
#define BTSTACK_ACL_BUFFERS_FULL 0x57
#define GATT_CLIENT_NOT_CONNECTED 0x93
#define GATT_CLIENT_BUSY 0x94
#define GATT_CLIENT_IN_WRONG_STATE 0x95
#define GATT_CLIENT_DIFFERENT_CONTEXT_FOR_ADDRESS_ALREADY_EXISTS 0x96
#define GATT_CLIENT_VALUE_TOO_LONG 0x97
#define GATT_CLIENT_CHARACTERISTIC_NOTIFICATION_NOT_SUPPORTED 0x98
#define GATT_CLIENT_CHARACTERISTIC_INDICATION_NOT_SUPPORTED 0x99
#define BLE_PERIPHERAL_OK 0

#define GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_NONE 0
#define GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_NOTIFICATION 1
#define GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_INDICATION 2

typedef struct {
    uint16_t start_group_handle;
    uint16_t end_group_handle;
    uint16_t uuid16;
    uint8_t uuid128[16];
} gatt_client_service_t;

typedef struct {
    uint16_t start_handle;
    uint16_t value_handle;
    uint16_t end_handle;
    uint16_t properties;
    uint16_t uuid16;
    uint8_t uuid128[16];
} gatt_client_characteristic_t;

typedef struct {
    hci_con_handle_t con_handle;
    uint16_t attribute_handle;
    uint8_t active;
} gatt_client_notification_t;

typedef enum BLEStatus {
    BLE_STATUS_OK,
    BLE_STATUS_DONE,  // e.g. for service or characteristic discovery done
    BLE_STATUS_CONNECTION_TIMEOUT,
    BLE_STATUS_CONNECTION_ERROR,
    BLE_STATUS_OTHER_ERROR
} BLEStatus;

class UUID {
private:
    uint8_t uuid[16];

public:
    UUID();
    UUID(const uint8_t uuid[16]);
    UUID(const char* uuidStr);
    const char* getUuidString() const;
    const char* getUuid128String() const;
    const uint8_t* getUuid(void) const;
    bool matches(UUID* uuid) const;
};

typedef enum BD_ADDR_TYPE { PUBLIC_ADDRESS = 0, PRIVAT_ADDRESS } BD_ADDR_TYPE;

class BD_ADDR {
private:
    uint8_t address[6];
    BD_ADDR_TYPE address_type;

public:
    BD_ADDR();
    BD_ADDR(const char* address_string, BD_ADDR_TYPE address_type = PUBLIC_ADDRESS);
    BD_ADDR(const uint8_t address[6], BD_ADDR_TYPE address_type = PUBLIC_ADDRESS);
    const uint8_t* getAddress();
    const char* getAddressString();
    BD_ADDR_TYPE getAddressType();
};

class BLEAdvertisement {
private:
    uint8_t advertising_event_type;
    uint8_t rssi;
    uint8_t data_length;
    uint8_t data[10 + LE_ADVERTISING_DATA_SIZE];
    BD_ADDR bd_addr;
    UUID* iBeacon_UUID;

public:
    BLEAdvertisement(uint8_t* event_packet);
    ~BLEAdvertisement();
    BD_ADDR* getBdAddr();
    BD_ADDR_TYPE getBdAddrType();
    int getRssi();
    bool containsService(UUID* service);
    bool nameHasPrefix(const char* namePrefix);
    const uint8_t* getAdvData();
    bool isIBeacon();
    const UUID* getIBeaconUUID();
    uint16_t getIBeaconMajorID();
    uint16_t getIBecaonMinorID();
    uint8_t getiBeaconMeasuredPower();
};

class BLECharacteristic {
private:
    gatt_client_notification_t notify;
    gatt_client_characteristic_t characteristic;
    UUID uuid;

public:
    BLECharacteristic();
    BLECharacteristic(gatt_client_characteristic_t characteristic);
    const UUID* getUUID();
    bool matches(UUID* uuid);
    bool isValueHandle(uint16_t value_handle);
    const gatt_client_characteristic_t* getCharacteristic();
    gatt_client_notification_t* getNotifier();
};

class BLEService {
private:
    gatt_client_service_t service;
    UUID uuid;

public:
    BLEService();
    BLEService(gatt_client_service_t service);
    const UUID* getUUID();
    bool matches(UUID* uuid);
    const gatt_client_service_t* getService();
};

class BLEDevice {
private:
    hci_con_handle_t handle;

public:
    BLEDevice();
    BLEDevice(hci_con_handle_t handle);
    hci_con_handle_t getHandle();

    // discovery of services and characteristics
    int discoverGATTServices();
    int discoverCharacteristicsForService(BLEService* service);

    // read/write
    int readCharacteristic(BLECharacteristic* characteristic);
    int writeCharacteristic(BLECharacteristic* characteristic, uint8_t* data, uint16_t size);
    int writeCharacteristicWithoutResponse(BLECharacteristic* characteristic, uint8_t* data, uint16_t size);

    // subscribe/unsubscribe
    int subscribeForNotifications(BLECharacteristic* characteristic);
    int unsubscribeFromNotifications(BLECharacteristic* characteristic);
    int subscribeForIndications(BLECharacteristic* characteristic);
    int unsubscribeFromIndications(BLECharacteristic* characteristic);
};

class BTstackManager {
public:
    BTstackManager(void);
    void setup(void);
    void setup(const char* name);
    void loop(void);

    void setPublicBdAddr(bd_addr_t addr);
    void enablePacketLogger();
    void enableDebugLogger();

    void setAdvData(uint16_t size, const uint8_t* data);
    void setScanData(uint16_t size, const uint8_t* data);
    void iBeaconConfigure(UUID* uuid, uint16_t major_id, uint16_t minor_id, uint8_t measured_power = 0xc6);
    void startAdvertising();
    void stopAdvertising();

    void bleStartScanning();
    void bleStopScanning();

    // connection management
    void bleConnect(BD_ADDR_TYPE address_type, const uint8_t address[6], int timeout_ms);
    void bleConnect(BD_ADDR_TYPE address_type, const char* address, int timeout_ms);
    void bleConnect(BD_ADDR* address, int timeout_ms);
    void bleConnect(BLEAdvertisement* advertisement, int timeout_ms);
    void bleDisconnect(BLEDevice* device);

    // discovery of services and characteristics
    int discoverGATTServices(BLEDevice* device);
    int discoverCharacteristicsForService(BLEDevice* peripheral, BLEService* service);

    // read/write
    int readCharacteristic(BLEDevice* device, BLECharacteristic* characteristic);
    int writeCharacteristic(BLEDevice* device, BLECharacteristic* characteristic, uint8_t* data, uint16_t size);
    int writeCharacteristicWithoutResponse(BLEDevice* device, BLECharacteristic* characteristic, uint8_t* data, uint16_t size);

    // subscribe/unsubscribe notification and indications
    int subscribeForNotifications(BLEDevice* device, BLECharacteristic* characteristic);
    int unsubscribeFromNotifications(BLEDevice* device, BLECharacteristic* characteristic);
    int subscribeForIndications(BLEDevice* device, BLECharacteristic* characteristic);
    int unsubscribeFromIndications(BLEDevice* device, BLECharacteristic* characteristic);

    // Callbacks
    void setBLEAdvertisementCallback(void (*)(BLEAdvertisement* bleAdvertisement));
    void setBLEDeviceConnectedCallback(void (*)(BLEStatus status, BLEDevice* device));
    void setBLEDeviceDisconnectedCallback(void (*)(BLEDevice* device));
    void setGATTServiceDiscoveredCallback(void (*)(BLEStatus status, BLEDevice* device, BLEService* bleService));
    void setGATTCharacteristicDiscoveredCallback(void (*)(BLEStatus status, BLEDevice* device, BLECharacteristic* characteristic));
    void setGATTCharacteristicReadCallback(void (*)(BLEStatus status, BLEDevice* device, uint8_t* value, uint16_t length));
    void setGATTCharacteristicNotificationCallback(void (*)(BLEDevice* device, uint16_t value_handle, uint8_t* value, uint16_t length));
    void setGATTCharacteristicIndicationCallback(void (*)(BLEDevice* device, uint16_t value_handle, uint8_t* value, uint16_t length));
    void setGATTDoneCallback(void (*)(BLEStatus status, BLEDevice* device));

    void setGATTCharacteristicWrittenCallback(void (*)(BLEStatus status, BLEDevice* device));
    void setGATTCharacteristicSubscribedCallback(void (*)(BLEStatus status, BLEDevice* device));
    void setGATTCharacteristicUnsubscribedCallback(void (*)(BLEStatus status, BLEDevice* device));

    void setGATTCharacteristicRead(uint16_t (*)(uint16_t characteristic_id, uint8_t* buffer, uint16_t buffer_size));
    void setGATTCharacteristicWrite(int (*)(uint16_t characteristic_id, uint8_t* buffer, uint16_t buffer_size));

    void addGATTService(UUID* uuid);
    uint16_t addGATTCharacteristic(UUID* uuid, uint16_t flags, const char* text);
    uint16_t addGATTCharacteristic(UUID* uuid, uint16_t flags, uint8_t* data, uint16_t data_len);
    uint16_t addGATTCharacteristicDynamic(UUID* uuid, uint16_t flags, uint16_t characteristic_id);
};

extern BTstackManager BTstack;

/* BTstack's own helpers the library's users reach for (btstack_util.h) */
char* bd_addr_to_str(const bd_addr_t addr);
char* uuid128_to_str(const uint8_t* uuid);
int uuid_has_bluetooth_prefix(const uint8_t* uuid128);
uint16_t little_endian_read_16(const uint8_t* buffer, int position);
uint32_t little_endian_read_32(const uint8_t* buffer, int position);
uint16_t big_endian_read_16(const uint8_t* buffer, int position);
uint32_t big_endian_read_32(const uint8_t* buffer, int position);
void little_endian_store_16(uint8_t* buffer, uint16_t position, uint16_t value);
void big_endian_store_16(uint8_t* buffer, uint16_t position, uint16_t value);

/* The ATT server's notifications (ble/att_server.h) */
int att_server_notify(hci_con_handle_t con_handle, uint16_t attribute_handle, const uint8_t* value, uint16_t value_len);
int att_server_indicate(hci_con_handle_t con_handle, uint16_t attribute_handle, const uint8_t* value, uint16_t value_len);
int att_server_can_send_packet_now(hci_con_handle_t con_handle);
