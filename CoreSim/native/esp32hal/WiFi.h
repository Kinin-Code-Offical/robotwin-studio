/*
 * WiFi for the RoboTwin ESP32 HAL model.
 *
 * Inside a RobotWin world (host with a radio medium, ABI 2) the station really
 * associates with an access point that exists in the world (a router object or another
 * ESP32 in soft-AP mode; without any router an implicit "virtual home network" accepts
 * any SSID). RSSI, scan results, association loss when out of range, IP addresses and
 * UDP / TCP-like traffic between ESP32s in the same world go through the medium.
 * There is no Internet and no DNS: hostByName() only parses dotted addresses.
 *
 * Without a medium (a lone board in a test bench) it is the old stub: begin() reports
 * WL_CONNECTED about one simulated second later with a fixed IP / MAC / RSSI, and every
 * network operation fails.
 */
#ifndef RW_WIFI_H
#define RW_WIFI_H
#include <functional>
#include "Arduino.h"
#include "IPAddress.h"
#include "Client.h"
#include "Udp.h"

typedef enum {
    WL_NO_SHIELD = 255,
    WL_STOPPED = 254,
    WL_IDLE_STATUS = 0,
    WL_NO_SSID_AVAIL = 1,
    WL_SCAN_COMPLETED = 2,
    WL_CONNECTED = 3,
    WL_CONNECT_FAILED = 4,
    WL_CONNECTION_LOST = 5,
    WL_DISCONNECTED = 6
} wl_status_t;

typedef enum { WIFI_MODE_NULL = 0, WIFI_MODE_STA, WIFI_MODE_AP, WIFI_MODE_APSTA, WIFI_MODE_MAX } wifi_mode_t;
#define WIFI_OFF WIFI_MODE_NULL
#define WIFI_STA WIFI_MODE_STA
#define WIFI_AP WIFI_MODE_AP
#define WIFI_AP_STA WIFI_MODE_APSTA
typedef wifi_mode_t WiFiMode_t;   /* the core's name */

typedef enum {
    WIFI_AUTH_OPEN = 0,
    WIFI_AUTH_WEP,
    WIFI_AUTH_WPA_PSK,
    WIFI_AUTH_WPA2_PSK,
    WIFI_AUTH_WPA_WPA2_PSK,
    WIFI_AUTH_WPA2_ENTERPRISE,
    WIFI_AUTH_WPA3_PSK,
    WIFI_AUTH_WPA2_WPA3_PSK,
    WIFI_AUTH_WAPI_PSK,
    WIFI_AUTH_OWE,
    WIFI_AUTH_WPA3_ENT_192,
    WIFI_AUTH_WPA3_EXT_PSK,
    WIFI_AUTH_WPA3_EXT_PSK_MIXED_MODE,
    WIFI_AUTH_DPP,
    WIFI_AUTH_WPA3_ENTERPRISE,
    WIFI_AUTH_WPA2_WPA3_ENTERPRISE,
    WIFI_AUTH_WPA_ENTERPRISE,
    WIFI_AUTH_UNKNOWN,
    WIFI_AUTH_MAX,
    WIFI_AUTH_ENTERPRISE = WIFI_AUTH_WPA2_ENTERPRISE
} wifi_auth_mode_t;

typedef enum {
    WIFI_POWER_19_5dBm = 78,
    WIFI_POWER_19dBm = 76,
    WIFI_POWER_18_5dBm = 74,
    WIFI_POWER_17dBm = 68,
    WIFI_POWER_15dBm = 60,
    WIFI_POWER_13dBm = 52,
    WIFI_POWER_11dBm = 44,
    WIFI_POWER_8_5dBm = 34,
    WIFI_POWER_7dBm = 28,
    WIFI_POWER_5dBm = 20,
    WIFI_POWER_2dBm = 8,
    WIFI_POWER_MINUS_1dBm = -4
} wifi_power_t;

#define WIFI_SCAN_RUNNING (-1)
#define WIFI_SCAN_FAILED (-2)
#define RW_WIFI_MAX_SCAN 20

/* [wifimgr] Network events (the core's NetworkEvents.h and the IDF's esp_wifi_types.h): delivered from a task of their
 * own, as the core's "arduino_events" task delivers them, when the station starts, connects, gets its address or loses
 * the network (with the reason), a scan ends, or the soft AP starts or stops. */
typedef enum {
    ARDUINO_EVENT_NONE = 0,
    ARDUINO_EVENT_ETH_START,
    ARDUINO_EVENT_ETH_STOP,
    ARDUINO_EVENT_ETH_CONNECTED,
    ARDUINO_EVENT_ETH_DISCONNECTED,
    ARDUINO_EVENT_ETH_GOT_IP,
    ARDUINO_EVENT_ETH_LOST_IP,
    ARDUINO_EVENT_ETH_GOT_IP6,
    ARDUINO_EVENT_WIFI_OFF = 100,   /* the core's own numbers: sketches print them */
    ARDUINO_EVENT_WIFI_READY,
    ARDUINO_EVENT_WIFI_SCAN_DONE,
    ARDUINO_EVENT_WIFI_FTM_REPORT,
    ARDUINO_EVENT_WIFI_STA_START = 110,
    ARDUINO_EVENT_WIFI_STA_STOP,
    ARDUINO_EVENT_WIFI_STA_CONNECTED,
    ARDUINO_EVENT_WIFI_STA_DISCONNECTED,
    ARDUINO_EVENT_WIFI_STA_AUTHMODE_CHANGE,
    ARDUINO_EVENT_WIFI_STA_GOT_IP,
    ARDUINO_EVENT_WIFI_STA_GOT_IP6,
    ARDUINO_EVENT_WIFI_STA_LOST_IP,
    ARDUINO_EVENT_WIFI_AP_START = 130,
    ARDUINO_EVENT_WIFI_AP_STOP,
    ARDUINO_EVENT_WIFI_AP_STACONNECTED,
    ARDUINO_EVENT_WIFI_AP_STADISCONNECTED,
    ARDUINO_EVENT_WIFI_AP_STAIPASSIGNED,
    ARDUINO_EVENT_WIFI_AP_PROBEREQRECVED,
    ARDUINO_EVENT_WIFI_AP_GOT_IP6,
    ARDUINO_EVENT_WPS_ER_SUCCESS = 140,
    ARDUINO_EVENT_WPS_ER_FAILED,
    ARDUINO_EVENT_WPS_ER_TIMEOUT,
    ARDUINO_EVENT_WPS_ER_PIN,
    ARDUINO_EVENT_WPS_ER_PBC_OVERLAP,
    ARDUINO_EVENT_SC_SCAN_DONE = 150,
    ARDUINO_EVENT_SC_FOUND_CHANNEL,
    ARDUINO_EVENT_SC_GOT_SSID_PSWD,
    ARDUINO_EVENT_SC_SEND_ACK_DONE,
    ARDUINO_EVENT_PROV_INIT = 160,
    ARDUINO_EVENT_PROV_DEINIT,
    ARDUINO_EVENT_PROV_START,
    ARDUINO_EVENT_PROV_END,
    ARDUINO_EVENT_PROV_CRED_RECV,
    ARDUINO_EVENT_PROV_CRED_FAIL,
    ARDUINO_EVENT_PROV_CRED_SUCCESS,
    ARDUINO_EVENT_PPP_START = 200,
    ARDUINO_EVENT_PPP_STOP,
    ARDUINO_EVENT_PPP_CONNECTED,
    ARDUINO_EVENT_PPP_DISCONNECTED,
    ARDUINO_EVENT_PPP_GOT_IP,
    ARDUINO_EVENT_PPP_LOST_IP,
    ARDUINO_EVENT_PPP_GOT_IP6,
    ARDUINO_EVENT_MAX
} arduino_event_id_t;
/* the core 1.x names */
#define SYSTEM_EVENT_WIFI_READY ARDUINO_EVENT_WIFI_READY
#define SYSTEM_EVENT_SCAN_DONE ARDUINO_EVENT_WIFI_SCAN_DONE
#define SYSTEM_EVENT_STA_START ARDUINO_EVENT_WIFI_STA_START
#define SYSTEM_EVENT_STA_STOP ARDUINO_EVENT_WIFI_STA_STOP
#define SYSTEM_EVENT_STA_CONNECTED ARDUINO_EVENT_WIFI_STA_CONNECTED
#define SYSTEM_EVENT_STA_DISCONNECTED ARDUINO_EVENT_WIFI_STA_DISCONNECTED
#define SYSTEM_EVENT_STA_GOT_IP ARDUINO_EVENT_WIFI_STA_GOT_IP
#define SYSTEM_EVENT_STA_LOST_IP ARDUINO_EVENT_WIFI_STA_LOST_IP
#define SYSTEM_EVENT_AP_START ARDUINO_EVENT_WIFI_AP_START
#define SYSTEM_EVENT_AP_STOP ARDUINO_EVENT_WIFI_AP_STOP

typedef enum {
    WIFI_REASON_UNSPECIFIED = 1,
    WIFI_REASON_AUTH_EXPIRE = 2,
    WIFI_REASON_AUTH_LEAVE = 3,
    WIFI_REASON_ASSOC_EXPIRE = 4,
    WIFI_REASON_ASSOC_TOOMANY = 5,
    WIFI_REASON_NOT_AUTHED = 6,
    WIFI_REASON_NOT_ASSOCED = 7,
    WIFI_REASON_ASSOC_LEAVE = 8,
    WIFI_REASON_4WAY_HANDSHAKE_TIMEOUT = 15,
    WIFI_REASON_BEACON_TIMEOUT = 200,
    WIFI_REASON_NO_AP_FOUND = 201,
    WIFI_REASON_AUTH_FAIL = 202,
    WIFI_REASON_ASSOC_FAIL = 203,
    WIFI_REASON_HANDSHAKE_TIMEOUT = 204,
    WIFI_REASON_CONNECTION_FAIL = 205
} wifi_err_reason_t;

typedef struct {
    uint8_t ssid[32];
    uint8_t ssid_len;
    uint8_t bssid[6];
    uint8_t channel;
    wifi_auth_mode_t authmode;
    uint16_t aid;
} wifi_event_sta_connected_t;
typedef struct {
    uint8_t ssid[32];
    uint8_t ssid_len;
    uint8_t bssid[6];
    uint8_t reason;
    int8_t rssi;
} wifi_event_sta_disconnected_t;
typedef struct {
    uint32_t status;
    uint8_t number;
    uint8_t scan_id;
} wifi_event_sta_scan_done_t;
typedef struct {
    uint32_t addr;
} esp_ip4_addr_t;
typedef struct {
    esp_ip4_addr_t ip;
    esp_ip4_addr_t netmask;
    esp_ip4_addr_t gw;
} esp_netif_ip_info_t;
typedef struct {
    int if_index;
    void* esp_netif;
    esp_netif_ip_info_t ip_info;
    bool ip_changed;
} ip_event_got_ip_t;
typedef union {
    wifi_event_sta_scan_done_t wifi_scan_done;
    wifi_event_sta_connected_t wifi_sta_connected;
    wifi_event_sta_disconnected_t wifi_sta_disconnected;
    ip_event_got_ip_t got_ip;
} arduino_event_info_t;
typedef struct {
    arduino_event_id_t event_id;
    arduino_event_info_t event_info;
} arduino_event_t;
typedef arduino_event_id_t WiFiEvent_t;
typedef arduino_event_info_t WiFiEventInfo_t;
typedef arduino_event_info_t system_event_info_t;
typedef void (*WiFiEventCb)(arduino_event_id_t event);
typedef std::function<void(arduino_event_id_t event, arduino_event_info_t info)> WiFiEventFuncCb;
typedef void (*WiFiEventSysCb)(arduino_event_t* event);
typedef size_t wifi_event_id_t;
typedef wifi_event_id_t WiFiEventId_t;

/* The core's WiFiGenericClass, as far as code names it: its static getMode(). */
class WiFiGenericClass {
public:
    static wifi_mode_t getMode();
};

/* The 3.x core's two interface objects, WiFi.STA and WiFi.AP: the station and the access point by themselves. */
class STAClass {
public:
    bool begin(bool tryConnect = false);
    bool end();
    bool connect();
    bool connect(const char* ssid, const char* passphrase = nullptr, int32_t channel = 0, const uint8_t* bssid = nullptr, bool connect = true);
    bool connect(const String& ssid, const String& passphrase = String()) { return connect(ssid.c_str(), passphrase.c_str()); }
    bool reconnect();
    bool disconnect(bool eraseap = false, unsigned long timeout = 0);
    bool config(IPAddress ip, IPAddress gateway, IPAddress subnet, IPAddress dns1 = (uint32_t)0, IPAddress dns2 = (uint32_t)0);
    wl_status_t status();
    bool started();
    bool connected();
    bool hasIP();
    IPAddress localIP();
    IPAddress subnetMask();
    IPAddress gatewayIP();
    IPAddress dnsIP(uint8_t n = 0);
    String macAddress();
    String SSID();
    String psk();
    String BSSIDstr();
    int8_t RSSI();
    const char* getHostname();
    bool setHostname(const char* hostname);
};

class APClass {
public:
    bool begin();
    bool end();
    bool create(const char* ssid, const char* passphrase = nullptr, int channel = 1, int ssid_hidden = 0, int max_connection = 4, bool ftm_responder = false);
    bool create(const String& ssid, const String& passphrase = String(), int channel = 1, int ssid_hidden = 0, int max_connection = 4) {
        return create(ssid.c_str(), passphrase.length() ? passphrase.c_str() : nullptr, channel, ssid_hidden, max_connection);
    }
    bool clear();
    bool config(IPAddress ip, IPAddress gateway, IPAddress subnet, IPAddress dhcp_lease_start = (uint32_t)0, IPAddress dns = (uint32_t)0);
    bool enableNAPT(bool enable = true);
    bool enableDhcpCaptivePortal() { return started(); }
    bool started();
    bool hasIP() { return started(); }
    IPAddress localIP();
    String macAddress();
    String SSID();
    uint8_t stationCount();
    const char* getHostname();
    bool setHostname(const char* hostname);
};

typedef enum { WIFI_BAND_MODE_2G_ONLY = 1, WIFI_BAND_MODE_5G_ONLY = 2, WIFI_BAND_MODE_AUTO = 3 } wifi_band_mode_t;

class WiFiClass : public WiFiGenericClass {
public:
    STAClass STA;
    APClass AP;
    /* the ESP32 has the 2.4 GHz band only */
    bool setBandMode(wifi_band_mode_t band_mode) { return band_mode != WIFI_BAND_MODE_5G_ONLY; }
    wifi_band_mode_t getBandMode() { return WIFI_BAND_MODE_2G_ONLY; }
    void setScanTimeout(uint32_t ms) { (void)ms; }
    void setScanActiveMinTime(uint32_t ms) { (void)ms; }
    wl_status_t begin(const char* ssid, const char* passphrase = nullptr, int32_t channel = 0, const uint8_t* bssid = nullptr, bool connect = true);
    wl_status_t begin(const String& ssid, const String& passphrase = String()) { return begin(ssid.c_str(), passphrase.c_str()); }
    wl_status_t begin();
    wl_status_t status();
    bool isConnected() { return status() == WL_CONNECTED; }
    bool disconnect(bool wifioff = false, bool eraseap = false);
    bool reconnect();
    uint8_t waitForConnectResult(unsigned long timeoutLength = 60000);

    bool mode(wifi_mode_t m);
    wifi_mode_t getMode() { return _mode; }
    bool enableSTA(bool enable) { return mode(enable ? (wifi_mode_t)(_mode | WIFI_MODE_STA) : (wifi_mode_t)(_mode & ~WIFI_MODE_STA)); }
    bool enableAP(bool enable) { return mode(enable ? (wifi_mode_t)(_mode | WIFI_MODE_AP) : (wifi_mode_t)(_mode & ~WIFI_MODE_AP)); }

    bool config(IPAddress local_ip, IPAddress gateway, IPAddress subnet, IPAddress dns1 = (uint32_t)0, IPAddress dns2 = (uint32_t)0);
    bool setHostname(const char* hostname);
    const char* getHostname() { return _hostname; }
    bool setAutoReconnect(bool) { return true; }
    bool getAutoReconnect() { return true; }
    bool setAutoConnect(bool) { return true; }
    bool setSleep(bool) { return true; }
    bool getSleep() { return true; }
    bool setTxPower(wifi_power_t) { return true; }
    wifi_power_t getTxPower() { return WIFI_POWER_19_5dBm; }
    void persistent(bool on) { _persistent = on; }   /* [nvs] begin() saves the network (the default) */
    void useStaticBuffers(bool) {}

    IPAddress localIP();
    IPAddress subnetMask();
    IPAddress gatewayIP();
    IPAddress dnsIP(uint8_t dns_no = 0);
    IPAddress broadcastIP();
    IPAddress networkID();
    uint8_t subnetCIDR() { return 24; }
    uint8_t* macAddress(uint8_t* mac);
    String macAddress();
    String SSID() const;
    String psk() const;
    uint8_t* BSSID(uint8_t* bssid = nullptr);
    String BSSIDstr();
    int8_t RSSI();
    int32_t channel();

    bool softAP(const char* ssid, const char* passphrase = nullptr, int channel = 1, int ssid_hidden = 0, int max_connection = 4, bool ftm_responder = false);
    bool softAP(const String& ssid, const String& passphrase = String(), int channel = 1, int ssid_hidden = 0, int max_connection = 4) {
        return softAP(ssid.c_str(), passphrase.c_str(), channel, ssid_hidden, max_connection);
    }
    bool softAPConfig(IPAddress local_ip, IPAddress gateway, IPAddress subnet) { _apIP = local_ip; (void)gateway; (void)subnet; return true; }
    bool softAPdisconnect(bool wifioff = false);
    uint8_t softAPgetStationNum();
    IPAddress softAPIP() { return _apIP; }
    IPAddress softAPBroadcastIP() { return IPAddress(_apIP[0], _apIP[1], _apIP[2], 255); }
    String softAPmacAddress();
    String softAPSSID() const { return String(_apSsid); }

    int16_t scanNetworks(bool async = false, bool show_hidden = false, bool passive = false, uint32_t max_ms_per_chan = 300, uint8_t channel = 0, const char* ssid = nullptr, const uint8_t* bssid = nullptr);
    int16_t scanComplete();
    void scanDelete() { _scanCount = WIFI_SCAN_FAILED; }
    String SSID(uint8_t networkItem);
    wifi_auth_mode_t encryptionType(uint8_t networkItem);
    int32_t RSSI(uint8_t networkItem);
    int32_t channel(uint8_t networkItem);
    uint8_t* BSSID(uint8_t networkItem, uint8_t* bssid = nullptr);
    String BSSIDstr(uint8_t networkItem);
    bool getNetworkInfo(uint8_t networkItem, String& ssid, uint8_t& encryptionType, int32_t& RSSI, uint8_t*& BSSID, int32_t& channel);

    static int hostByName(const char* aHostname, IPAddress& aResult);

    /* [wifimgr] events, delivered from their own task (see above) */
    wifi_event_id_t onEvent(WiFiEventCb cbEvent, arduino_event_id_t event = ARDUINO_EVENT_MAX);
    wifi_event_id_t onEvent(WiFiEventFuncCb cbEvent, arduino_event_id_t event = ARDUINO_EVENT_MAX);
    wifi_event_id_t onEvent(WiFiEventSysCb cbEvent, arduino_event_id_t event = ARDUINO_EVENT_MAX);
    void removeEvent(WiFiEventCb cbEvent, arduino_event_id_t event = ARDUINO_EVENT_MAX);
    void removeEvent(WiFiEventSysCb cbEvent, arduino_event_id_t event = ARDUINO_EVENT_MAX);
    void removeEvent(wifi_event_id_t id);
    bool softAPsetHostname(const char* hostname);
    const char* softAPgetHostname() { return _apHostname; }

    /* Simulator: the event task's look at the state (internal). */
    void rwEventTick();
    /* Simulator: the station's configuration as stored (what esp_wifi_get_config reads, connected or not). */
    const char* rwStoredSsid() {
        loadSaved();
        return _ssid;
    }
    const char* rwStoredPsk() {
        loadSaved();
        return _psk;
    }

    /* Simulator: the scan found the virtual home network only, which lets in any name (a world without a router). */
    bool rwHomeNetwork();
    /* Simulator: true when this board runs inside a RobotWin world radio medium. */
    static bool simulatedMedium();

private:
    bool isConnectedConst() const;
    void refresh();
    wifi_mode_t _mode = WIFI_MODE_NULL;
    bool _began = false;
    uint64_t _connectAtNs = 0;
    char _ssid[33] = {0};
    char _psk[65] = {0};
    char _apSsid[33] = {0};
    char _hostname[33] = "esp32-robotwin";
    char _apHostname[33] = "esp32-robotwin";
    /* [nvs] the station's network as saved in the flash's NVS (read once a boot, on first need) */
    bool _persistent = true;
    bool _savedLoaded = false;
    void loadSaved();
    void save();
    /* [wifimgr] the state the event task last saw */
    bool _evStarted = false;
    int _evStatus = WL_IDLE_STATUS;
    wifi_mode_t _evMode = WIFI_MODE_NULL;
    bool _evAp = false;
    bool _scanDone = false;
    IPAddress _localIP = IPAddress(192, 168, 1, 77);
    IPAddress _gateway = IPAddress(192, 168, 1, 1);
    IPAddress _subnet = IPAddress(255, 255, 255, 0);
    IPAddress _dns = IPAddress(192, 168, 1, 1);
    IPAddress _apIP = IPAddress(192, 168, 4, 1);
    int16_t _scanCount = WIFI_SCAN_FAILED;
    uint64_t _scanEndNs = 0;
    int16_t scanRead();
    /* medium state (refreshed by status()) */
    int _medStatus = WL_IDLE_STATUS;
    int _medRssi = 0;
    uint32_t _medIp = 0;
    uint32_t _medGw = 0;
    int _medChannel = 0;
    uint8_t _medBssid[6] = {0};
    struct ScanItem {
        char ssid[33];
        int8_t rssi;
        uint8_t channel;
        uint8_t auth;
        uint8_t bssid[6];
    } _scan[RW_WIFI_MAX_SCAN];
    void setRadio();
};

extern WiFiClass WiFi;

/* ---- TCP-like stream between ESP32s of the same world (reliable, ordered, with link latency) ---- */
class WiFiClient : public Client {
public:
    WiFiClient() {}
    explicit WiFiClient(int id) : _id(id) {}
    int connect(IPAddress ip, uint16_t port) override;
    int connect(const char* host, uint16_t port) override;
    int connect(IPAddress ip, uint16_t port, int32_t) { return connect(ip, port); }
    int connect(const char* host, uint16_t port, int32_t) { return connect(host, port); }
    size_t write(uint8_t b) override { return write(&b, 1); }
    size_t write(const uint8_t* buf, size_t size) override;
    using Print::write;
    int available() override;
    int read() override;
    int read(uint8_t* buf, size_t size) override;
    int peek() override;
    void flush() override {}
    void clear() {   /* what has come in is let go */
        while (available() > 0) read();
    }
    void stop() override;
    uint8_t connected() override;
    void setNoDelay(bool) {}
    operator bool() override { return _id > 0 && connected(); }
    IPAddress remoteIP();
    uint16_t remotePort();
    /* [wifimgr] the board's own end of the connection: its soft AP's address when the peer is on that network (the
     * phone on a configuration portal), else the station's */
    IPAddress localIP();
    uint16_t localPort() { return 0; }
    int fd() const { return _id; }

protected:
    bool _secure = false;   /* [netsrv-tls] WiFiClientSecure */

private:
    int fill();
    int _id = 0;
    uint8_t _rx[256];
    int _rxLen = 0;
    int _rxPos = 0;
};

class WiFiServer {
public:
    explicit WiFiServer(uint16_t port = 80, uint8_t max_clients = 4) : _port(port) { (void)max_clients; }
    void begin(uint16_t port = 0);
    void end();
    void close() { end(); }
    void stop() { end(); }
    WiFiClient available() { return accept(); }
    WiFiClient accept();
    bool hasClient();
    void setNoDelay(bool) {}
    operator bool() { return _listening; }

private:
    uint16_t _port;
    bool _listening = false;
    int _pending = 0;
};

class WiFiUDP : public UDP {
public:
    uint8_t begin(uint16_t port) override;
    uint8_t begin(IPAddress, uint16_t port) { return begin(port); }
    uint8_t beginMulticast(IPAddress, uint16_t port) override { return begin(port); }
    void stop() override;
    int beginPacket(IPAddress ip, uint16_t port) override;
    int beginPacket(const char* host, uint16_t port) override;
    int beginPacket() { return beginPacket(_remoteIP, _remotePort); }
    int endPacket() override;
    size_t write(uint8_t b) override { return write(&b, 1); }
    size_t write(const uint8_t* buf, size_t size) override;
    using Print::write;
    int parsePacket() override;
    int available() override { return _rxLen - _rxPos; }
    int read() override { return _rxPos < _rxLen ? _rx[_rxPos++] : -1; }
    int read(unsigned char* buf, size_t len) override;
    int read(char* buf, size_t len) override { return read(reinterpret_cast<unsigned char*>(buf), len); }
    int peek() override { return _rxPos < _rxLen ? _rx[_rxPos] : -1; }
    void flush() override { _rxPos = _rxLen; }
    void clear() { _rxPos = _rxLen; }
    IPAddress remoteIP() override { return _remoteIP; }
    uint16_t remotePort() override { return _remotePort; }

private:
    uint16_t _port = 0;
    uint32_t _txIp = 0;
    uint16_t _txPort = 0;
    int _txLen = -1;
    uint8_t _tx[1472];
    uint8_t _rx[1472];
    int _rxLen = 0;
    int _rxPos = 0;
    IPAddress _remoteIP;
    uint16_t _remotePort = 0;
};

/* The 3.x core's names: its NetworkClient, NetworkServer and NetworkUDP are what WiFiClient & co. are here, and its Network
 * object the events and the name service every interface shares. */
typedef WiFiClient NetworkClient;
typedef WiFiServer NetworkServer;
typedef WiFiUDP NetworkUDP;
typedef wifi_event_id_t network_event_handle_t;

class NetworkManager {
public:
    bool begin() { return true; }
    int hostByName(const char* name, IPAddress& result) { return WiFi.hostByName(name, result); }
    uint8_t* macAddress(uint8_t* mac) { return WiFi.macAddress(mac); }
    String macAddress() { return WiFi.macAddress(); }
    static const char* getHostname() { return WiFi.getHostname(); }
    static bool setHostname(const char* name) { return WiFi.setHostname(name); }
    template <typename F> network_event_handle_t onEvent(F callback, arduino_event_id_t event = ARDUINO_EVENT_MAX) { return WiFi.onEvent(callback, event); }
    template <typename F> void removeEvent(F callback, arduino_event_id_t event = ARDUINO_EVENT_MAX) { WiFi.removeEvent(callback, event); }
    void removeEvent(network_event_handle_t id) { WiFi.removeEvent(id); }
};
extern NetworkManager Network;

#endif
