/* [nimble] NimBLE-Arduino 2.6.0's API on the radio medium for the fast mode (see NimBLEDevice.h). */
#if !defined(ROBOTWIN_RP2040) && !defined(ROBOTWIN_STM32)
#include "NimBLEDevice.h"
#include "rw_internal.h"
#include <algorithm>

void rw_hal_set_bt(unsigned user, bool on);

namespace {

const uint64_t kInterval = 15000000ull;     // the medium's connection interval
const uint64_t kPoll = 2000000ull;          // the host task's turn
const uint64_t kScanDefault = 30000000ull;  // BLE_GAP_SCAN_FAST_INTERVAL_MIN / _WINDOW: 30 ms
const uint32_t kLive = 0x80000000u;

#pragma pack(push, 1)
struct CharIn {
    char svc[40];
    char chr[40];
    uint32_t props;
};
struct FindIn {
    int32_t conn;
    char svc[40];
    char chr[40];
};
struct FindOut {
    int32_t handle;
    uint32_t props;
};
struct PollOut {
    int32_t kind;
    int32_t conn;
    int32_t handle;
    uint8_t addr[6];
    uint16_t len;
    uint8_t data[512];
};
struct AdvRawIn {
    int32_t on;
    int32_t interval_us;
    int32_t connectable;
    uint8_t adv_len;
    uint8_t adv[31];
    uint8_t sr_len;
    uint8_t sr[31];
};
struct ScanAirIn {
    uint64_t from_ns;
    uint64_t to_ns;
    int32_t active;
};
#pragma pack(pop)

bool g_init = false;
bool g_task = false;
std::string* g_name = nullptr;
uint8_t g_mac[6] = {0x24, 0x0A, 0xC4, 0x5A, 0x7E, 0x13};
uint16_t g_mtu = 255;
NimBLEServer* g_server = nullptr;
NimBLEScan* g_scan = nullptr;
NimBLEAdvertising* g_adv = nullptr;
std::vector<NimBLEClient*>* g_clients = nullptr;
std::vector<NimBLECharacteristic*>* g_local = nullptr;
std::vector<NimBLERemoteCharacteristic*>* g_remote = nullptr;

const uint8_t kBase[16] = {0xFB, 0x34, 0x9B, 0x5F, 0x80, 0x00, 0x00, 0x80, 0x00, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00};

/* Arduino's property bits (the medium's) from NimBLE's (ATT's in the low byte) and back */
uint32_t arduino_props(uint16_t p) {
    return ((p & BLE_GATT_CHR_F_READ) ? 1u : 0u) | ((p & BLE_GATT_CHR_F_WRITE) ? 2u : 0u) | ((p & BLE_GATT_CHR_F_NOTIFY) ? 4u : 0u) |
           ((p & BLE_GATT_CHR_F_BROADCAST) ? 8u : 0u) | ((p & BLE_GATT_CHR_F_INDICATE) ? 16u : 0u) | ((p & BLE_GATT_CHR_F_WRITE_NO_RSP) ? 32u : 0u);
}

uint16_t nimble_props(uint32_t p) {
    return (uint16_t)(((p & 1) ? BLE_GATT_CHR_F_READ : 0) | ((p & 2) ? BLE_GATT_CHR_F_WRITE : 0) | ((p & 4) ? BLE_GATT_CHR_F_NOTIFY : 0) |
                      ((p & 8) ? BLE_GATT_CHR_F_BROADCAST : 0) | ((p & 16) ? BLE_GATT_CHR_F_INDICATE : 0) | ((p & 32) ? BLE_GATT_CHR_F_WRITE_NO_RSP : 0));
}

void copy_str(char* dst, size_t size, const std::string& s) {
    memset(dst, 0, size);
    strncpy_s(dst, size, s.c_str(), _TRUNCATE);
}

/* the medium's UUID text: the full form for 128 bits, "0000xxxx-…" for 16/32 */
std::string medium_uuid(const NimBLEUUID& u) {
    uint8_t f[16];
    u.full(f);
    char buf[40];
    snprintf(buf, sizeof buf, "%02x%02x%02x%02x-%02x%02x-%02x%02x-%02x%02x-%02x%02x%02x%02x%02x%02x", f[15], f[14], f[13], f[12], f[11], f[10], f[9], f[8], f[7],
             f[6], f[5], f[4], f[3], f[2], f[1], f[0]);
    return buf;
}

NimBLEUUID from_medium(const char* text) {
    std::string s(text);
    std::string hex;
    for (char c : s)
        if (isxdigit((unsigned char)c)) hex += c;
    if (hex.size() == 4) return NimBLEUUID((uint16_t)strtoul(hex.c_str(), nullptr, 16));
    if (hex.size() == 32) {
        NimBLEUUID u(s);
        if (u.bitSize() == 128) {
            uint8_t f[16];
            u.full(f);
            if (memcmp(f, kBase, 12) == 0) {
                uint32_t v = (uint32_t)f[12] | (uint32_t)f[13] << 8 | (uint32_t)f[14] << 16 | (uint32_t)f[15] << 24;
                return v <= 0xFFFF ? NimBLEUUID((uint16_t)v) : NimBLEUUID(v);   // a Bluetooth SIG UUID shows short, as NimBLE finds it
            }
        }
        return u;
    }
    return NimBLEUUID(s);
}

void ensure_lists() {
    if (!g_clients) g_clients = new std::vector<NimBLEClient*>();
    if (!g_local) g_local = new std::vector<NimBLECharacteristic*>();
    if (!g_remote) g_remote = new std::vector<NimBLERemoteCharacteristic*>();
}

NimBLECharacteristic* local_by_handle(int h) {
    if (!g_local) return nullptr;
    for (auto* c : *g_local)
        if (c->m_handle == h) return c;
    return nullptr;
}

NimBLEClient* client_by_conn(int conn) {
    if (!g_clients) return nullptr;
    for (auto* c : *g_clients)
        if (c->m_conn == conn) return c;
    return nullptr;
}

NimBLEConnInfo info_for(int conn, const uint8_t addr[6], bool master) {
    NimBLEConnInfo i;
    i.m_addr = NimBLEAddress::fromMsbFirst(addr);
    i.m_handle = (uint16_t)conn;
    i.m_master = master;
    return i;
}

void wait(uint64_t ns) { rw::sleep_until(rw::now_ns() + ns); }

void dispatch(PollOut& ev) {
    uint16_t len = ev.len < 511 ? ev.len : 511;
    ev.data[len] = 0;
    switch (ev.kind) {
        case 1: {   // a notification to a client of ours
            if (!g_remote) break;
            for (auto* r : *g_remote) {
                if (!r->m_listening || !r->m_service || !r->m_service->m_client || r->m_service->m_client->m_conn != ev.conn || r->m_handle != ev.handle) continue;
                r->m_value.setValue(ev.data, len);
                r->m_value.setTimeStamp();
                if (r->m_notify) r->m_notify(r, ev.data, len, (r->m_props & BLE_GATT_CHR_F_NOTIFY) != 0);
            }
            break;
        }

        case 2: {   // a client wrote our characteristic: the value, then onWrite()
            NimBLECharacteristic* c = local_by_handle(ev.handle);
            NimBLEConnInfo info = info_for(ev.conn, ev.addr, false);
            if (c) c->rwWritten(ev.data, len, info);
            break;
        }

        case 3: {   // a central connected to our server
            if (!g_server) break;
            NimBLEConnInfo info = info_for(ev.conn, ev.addr, false);
            g_server->m_peers.push_back((uint16_t)ev.conn);
            g_server->m_peerInfo.push_back(info);
            if (g_adv) g_adv->rwStopped(true);
            if (g_server->m_cb) g_server->m_cb->onConnect(g_server, info);
            break;
        }

        case 4: {   // a disconnection: our client's, or a central's from our server
            int reason = BLE_HS_ERR_HCI_BASE + BLE_ERR_REM_USER_CONN_TERM;
            if (NimBLEClient* c = client_by_conn(ev.conn)) {
                c->m_conn = 0;
                if (c->m_cb) c->m_cb->onDisconnect(c, reason);
                break;
            }

            if (!g_server) break;
            NimBLEConnInfo info = info_for(ev.conn, ev.addr, false);
            for (size_t i = 0; i < g_server->m_peers.size(); i++) {
                if (g_server->m_peers[i] != ev.conn) continue;
                info = g_server->m_peerInfo[i];
                g_server->m_peers.erase(g_server->m_peers.begin() + i);
                g_server->m_peerInfo.erase(g_server->m_peerInfo.begin() + i);
                break;
            }

            if (g_server->m_cb) g_server->m_cb->onDisconnect(g_server, info, reason);
            if (g_server->m_advertiseOnDisconnect) g_server->startAdvertising();
            break;
        }

        case 5: {   // a client wrote a CCCD
            NimBLECharacteristic* c = local_by_handle(ev.handle);
            NimBLEConnInfo info = info_for(ev.conn, ev.addr, false);
            if (c) c->rwSubscribed(len > 0 && ev.data[0], info);
            break;
        }

        case 6: {   // a client reads: onRead(), and the value is the answer
            NimBLECharacteristic* c = local_by_handle(ev.handle);
            NimBLEConnInfo info = info_for(ev.conn, ev.addr, false);
            if (c) c->rwRead(info);
            break;
        }
    }
}

/* NimBLE's host task: the controller's events to the callbacks, the scan's reports, advertising that runs out. */
void host_task(void*) {
    static PollOut ev;
    for (;;) {
        for (int k = 0; k < 16; k++) {
            memset(&ev, 0, 24);
            if (rw::radio(RW_RADIO_BLE_POLL, nullptr, 0, &ev, sizeof ev - 1) != 1) break;
            dispatch(ev);
        }

        if (g_scan) g_scan->rwPoll(rw::now_ns());
        if (g_adv && g_adv->m_until && rw::now_ns() >= g_adv->m_until) g_adv->rwTimeout();
        rw::sleep_until(rw::now_ns() + kPoll);
    }
}

void ensure_task() {
    if (g_task || !rw::radio_available()) return;
    g_task = true;
    rw::create_task(host_task, "nimble_host", 4096, nullptr, 21);
}

/* the AD structures' payloads of one type in an advertisement (and its scan response), in order */
std::vector<std::string> ad_all(const std::vector<uint8_t>& p, uint8_t type) {
    std::vector<std::string> out;
    for (size_t i = 0; i + 1 < p.size();) {
        uint8_t l = p[i];
        if (l == 0 || i + 1 + l > p.size()) break;
        if (p[i + 1] == type) out.emplace_back((const char*)&p[i + 2], (size_t)(l - 1));
        i += 1 + l;
    }
    return out;
}

}  // namespace

namespace rw {
void hal_nimble_reset() {
    /* the previous run's objects lived in the sketch heap, which is gone */
    g_init = false;
    g_task = false;
    g_name = nullptr;
    g_mtu = 255;
    g_server = nullptr;
    g_scan = nullptr;
    g_adv = nullptr;
    g_clients = nullptr;
    g_local = nullptr;
    g_remote = nullptr;
}
}  // namespace rw

/* ---------------------------------------------------------------- UUID */
NimBLEUUID::NimBLEUUID(const std::string& value) {
    std::string v = value;
    if (v.size() > 2 && v[0] == '0' && (v[1] == 'x' || v[1] == 'X')) v = v.substr(2);
    if (v.length() == 4) {
        uint16_t x = (uint16_t)strtoul(v.c_str(), nullptr, 16);
        m_bits = 16;
        m_v[0] = (uint8_t)x;
        m_v[1] = (uint8_t)(x >> 8);
    } else if (v.length() == 8) {
        uint32_t x = (uint32_t)strtoul(v.c_str(), nullptr, 16);
        m_bits = 32;
        memcpy(m_v, &x, 4);
    } else if (v.length() == 36) {
        int k = 15;
        for (size_t i = 0; i + 1 < v.size() && k >= 0;) {
            if (v[i] == '-') {
                i++;
                continue;
            }
            char two[3] = {v[i], v[i + 1], 0};
            m_v[k--] = (uint8_t)strtoul(two, nullptr, 16);
            i += 2;
        }
        m_bits = 128;
    } else if (v.length() == 16) {
        memcpy(m_v, v.data(), 16);
        m_bits = 128;
    }
}

NimBLEUUID::NimBLEUUID(uint16_t uuid) {
    m_bits = 16;
    m_v[0] = (uint8_t)uuid;
    m_v[1] = (uint8_t)(uuid >> 8);
}

NimBLEUUID::NimBLEUUID(uint32_t uuid) {
    m_bits = 32;
    memcpy(m_v, &uuid, 4);
}

NimBLEUUID::NimBLEUUID(const uint8_t* pData, size_t size) {
    if (size == 2 || size == 4 || size == 16) {
        m_bits = (uint8_t)(size * 8);
        memcpy(m_v, pData, size);
    }
}

NimBLEUUID::NimBLEUUID(uint32_t first, uint16_t second, uint16_t third, uint64_t fourth) {
    m_bits = 128;
    memcpy(m_v + 12, &first, 4);
    memcpy(m_v + 10, &second, 2);
    memcpy(m_v + 8, &third, 2);
    memcpy(m_v, &fourth, 8);
}

NimBLEUUID NimBLEUUID::fromString(const std::string& uuid) { return NimBLEUUID(uuid); }

void NimBLEUUID::full(uint8_t out[16]) const {
    if (m_bits == 128) {
        memcpy(out, m_v, 16);
        return;
    }
    memcpy(out, kBase, 16);
    memcpy(out + 12, m_v, m_bits == 16 ? 2 : 4);
}

const NimBLEUUID& NimBLEUUID::to128() {
    if (m_bits && m_bits != 128) {
        uint8_t f[16];
        full(f);
        memcpy(m_v, f, 16);
        m_bits = 128;
    }
    return *this;
}

const NimBLEUUID& NimBLEUUID::to16() {
    if (m_bits == 128 && memcmp(m_v, kBase, 12) == 0 && m_v[14] == 0 && m_v[15] == 0) {
        uint8_t a = m_v[12], b = m_v[13];
        memset(m_v, 0, 16);
        m_v[0] = a;
        m_v[1] = b;
        m_bits = 16;
    }
    return *this;
}

bool NimBLEUUID::operator==(const NimBLEUUID& rhs) const {
    if (!m_bits || !rhs.m_bits) return false;
    uint8_t a[16], b[16];
    full(a);
    rhs.full(b);
    return memcmp(a, b, 16) == 0;
}

NimBLEUUID::operator std::string() const {
    char buf[40];
    if (m_bits == 16) snprintf(buf, sizeof buf, "0x%04x", (unsigned)(m_v[0] | m_v[1] << 8));
    else if (m_bits == 32) snprintf(buf, sizeof buf, "0x%08x", (unsigned)(m_v[0] | m_v[1] << 8 | m_v[2] << 16 | (uint32_t)m_v[3] << 24));
    else if (m_bits == 128)
        snprintf(buf, sizeof buf, "%02x%02x%02x%02x-%02x%02x-%02x%02x-%02x%02x-%02x%02x%02x%02x%02x%02x", m_v[15], m_v[14], m_v[13], m_v[12], m_v[11], m_v[10], m_v[9],
                 m_v[8], m_v[7], m_v[6], m_v[5], m_v[4], m_v[3], m_v[2], m_v[1], m_v[0]);
    else buf[0] = 0;
    return buf;
}

/* ---------------------------------------------------------------- address */
NimBLEAddress::NimBLEAddress(const uint8_t address[6], uint8_t type) : m_type(type) { memcpy(m_val, address, 6); }

NimBLEAddress::NimBLEAddress(const std::string& addr, uint8_t type) : m_type(type) {
    memset(m_val, 0, 6);
    if (addr.length() == 6) {
        std::reverse_copy(addr.data(), addr.data() + 6, m_val);
        return;
    }
    if (addr.length() == 17) {
        std::string mac;
        for (char c : addr)
            if (c != ':') mac += c;
        uint64_t a = strtoull(mac.c_str(), nullptr, 16);
        memcpy(m_val, &a, 6);
    }
}

NimBLEAddress::NimBLEAddress(const uint64_t& address, uint8_t type) : m_type(type) { memcpy(m_val, &address, 6); }

bool NimBLEAddress::isNull() const {
    for (uint8_t b : m_val)
        if (b) return false;
    return true;
}

const NimBLEAddress& NimBLEAddress::reverseByteOrder() {
    std::reverse(m_val, m_val + 6);
    return *this;
}

NimBLEAddress::operator std::string() const {
    char b[18];
    snprintf(b, sizeof b, "%02x:%02x:%02x:%02x:%02x:%02x", m_val[5], m_val[4], m_val[3], m_val[2], m_val[1], m_val[0]);
    return b;
}

NimBLEAddress::operator uint64_t() const {
    uint64_t a = 0;
    memcpy(&a, m_val, 6);
    return a;
}

void NimBLEAddress::msbFirst(uint8_t out[6]) const {
    for (int i = 0; i < 6; i++) out[i] = m_val[5 - i];
}

NimBLEAddress NimBLEAddress::fromMsbFirst(const uint8_t a[6]) {
    uint8_t v[6];
    for (int i = 0; i < 6; i++) v[i] = a[5 - i];
    return NimBLEAddress(v, BLE_ADDR_PUBLIC);
}

std::string NimBLEConnInfo::toString() const {
    char b[160];
    snprintf(b, sizeof b, "Address: %s\nConnection handle: %u\nMTU: %u\nRole: %s", m_addr.toString().c_str(), m_handle, getMTU(), m_master ? "Master" : "Slave");
    return b;
}

/* ---------------------------------------------------------------- the device */
bool NimBLEDevice::init(const std::string& deviceName) {
    if (g_init) return true;
    rw::charge(rw::cost(50000000.0));   // the controller and the host stack start: ≈ 50 ms
    rw_hal_set_bt(1, true);             // [radio-current] the controller draws while it is on
    ensure_lists();
    if (!g_name) g_name = new std::string();
    *g_name = deviceName;
    g_init = true;
    if (!rw::radio_available()) {
        rw::log_once(0xB71, RW_LOG_INFO, "NimBLE on a lone board: no other radios exist (place the board in a RobotWin world)");
        return true;
    }

    uint8_t mac[6];
    if (rw::radio(RW_RADIO_BLE_INIT, deviceName.c_str(), (int)deviceName.length() + 1, mac, 6) >= 6) memcpy(g_mac, mac, 6);
    ensure_task();
    return true;
}

bool NimBLEDevice::deinit(bool) {
    if (g_adv) g_adv->stop();
    g_init = false;
    rw_hal_set_bt(1, false);
    return true;
}

bool NimBLEDevice::setDeviceName(const std::string& deviceName) {
    if (!g_name) g_name = new std::string();
    *g_name = deviceName;
    return true;
}

bool NimBLEDevice::isInitialized() { return g_init; }

NimBLEAddress NimBLEDevice::getAddress() { return NimBLEAddress::fromMsbFirst(g_mac); }

std::string NimBLEDevice::toString() { return getAddress().toString(); }

bool NimBLEDevice::setMTU(uint16_t mtu) {
    if (mtu < 23 || mtu > 527) return false;
    g_mtu = mtu;
    return true;
}

uint16_t NimBLEDevice::getMTU() { return g_mtu; }

NimBLEScan* NimBLEDevice::getScan() {
    if (!g_scan) g_scan = new NimBLEScan();
    return g_scan;
}

NimBLEServer* NimBLEDevice::createServer() {
    if (!g_server) g_server = new NimBLEServer();
    ensure_task();
    return g_server;
}

NimBLEServer* NimBLEDevice::getServer() { return g_server; }

NimBLEAdvertising* NimBLEDevice::getAdvertising() {
    if (!g_adv) g_adv = new NimBLEAdvertising();
    return g_adv;
}

bool NimBLEDevice::startAdvertising(uint32_t duration) { return getAdvertising()->start(duration); }

bool NimBLEDevice::stopAdvertising() { return getAdvertising()->stop(); }

NimBLEClient* NimBLEDevice::createClient() { return createClient(NimBLEAddress()); }

NimBLEClient* NimBLEDevice::createClient(const NimBLEAddress& peerAddress) {
    ensure_lists();
    if (g_clients->size() >= 3) return nullptr;   // MYNEWT_VAL(BLE_MAX_CONNECTIONS): 3
    auto* c = new NimBLEClient(peerAddress);
    g_clients->push_back(c);
    ensure_task();
    return c;
}

bool NimBLEDevice::deleteClient(NimBLEClient* pClient) {
    if (!pClient || !g_clients) return false;
    if (pClient->isConnected()) pClient->disconnect();
    auto it = std::find(g_clients->begin(), g_clients->end(), pClient);
    if (it == g_clients->end()) return false;
    g_clients->erase(it);
    return true;
}

NimBLEClient* NimBLEDevice::getClientByHandle(uint16_t connHandle) { return client_by_conn(connHandle); }

NimBLEClient* NimBLEDevice::getClientByPeerAddress(const NimBLEAddress& peerAddress) {
    if (!g_clients) return nullptr;
    for (auto* c : *g_clients)
        if (c->m_peer == peerAddress) return c;
    return nullptr;
}

NimBLEClient* NimBLEDevice::getDisconnectedClient() {
    if (!g_clients) return nullptr;
    for (auto* c : *g_clients)
        if (!c->isConnected()) return c;
    return nullptr;
}

size_t NimBLEDevice::getCreatedClientCount() { return g_clients ? g_clients->size() : 0; }

std::vector<NimBLEClient*> NimBLEDevice::getConnectedClients() {
    std::vector<NimBLEClient*> out;
    if (g_clients)
        for (auto* c : *g_clients)
            if (c->isConnected()) out.push_back(c);
    return out;
}

/* ---------------------------------------------------------------- the server */
NimBLEService* NimBLEServer::createService(const NimBLEUUID& uuid) {
    auto* s = new NimBLEService(uuid);
    m_services.push_back(s);
    return s;
}

NimBLEService* NimBLEServer::getServiceByUUID(const NimBLEUUID& uuid, uint16_t instanceId) const {
    uint16_t n = 0;
    for (auto* s : m_services)
        if (s->getUUID() == uuid && n++ == instanceId) return s;
    return nullptr;
}

void NimBLEServer::addService(NimBLEService* service) {
    if (service && std::find(m_services.begin(), m_services.end(), service) == m_services.end()) m_services.push_back(service);
}

/* the GATT table goes to the controller: every characteristic of every service */
bool NimBLEServer::start() {
    for (auto* s : m_services)
        for (auto* c : s->getCharacteristics()) c->rwRegister();
    m_started = true;
    return true;
}

uint8_t NimBLEServer::getConnectedCount() const { return (uint8_t)m_peers.size(); }

bool NimBLEServer::disconnect(uint16_t connHandle, uint8_t) const {
    int32_t c = connHandle;
    if (std::find(m_peers.begin(), m_peers.end(), connHandle) == m_peers.end()) return false;
    rw::radio(RW_RADIO_BLE_DISCONNECT, &c, sizeof c, nullptr, 0);
    return true;
}

NimBLEConnInfo NimBLEServer::getPeerInfo(uint8_t index) const { return index < m_peerInfo.size() ? m_peerInfo[index] : NimBLEConnInfo(); }

NimBLEConnInfo NimBLEServer::getPeerInfo(const NimBLEAddress& address) const {
    for (auto& i : m_peerInfo)
        if (i.getAddress() == address) return i;
    return NimBLEConnInfo();
}

NimBLEConnInfo NimBLEServer::getPeerInfoByHandle(uint16_t connHandle) const {
    for (auto& i : m_peerInfo)
        if (i.getConnHandle() == connHandle) return i;
    return NimBLEConnInfo();
}

NimBLEAdvertising* NimBLEServer::getAdvertising() const { return NimBLEDevice::getAdvertising(); }

bool NimBLEServer::startAdvertising(uint32_t duration) const { return NimBLEDevice::startAdvertising(duration); }

bool NimBLEServer::stopAdvertising() const { return NimBLEDevice::stopAdvertising(); }

NimBLEServer* NimBLEService::getServer() const { return g_server; }

NimBLECharacteristic* NimBLEService::createCharacteristic(const NimBLEUUID& uuid, uint32_t properties, uint16_t max_len) {
    auto* c = new NimBLECharacteristic(uuid, (uint16_t)properties, max_len, this);
    addCharacteristic(c);
    return c;
}

void NimBLEService::addCharacteristic(NimBLECharacteristic* c) {
    if (!c) return;
    c->setService(this);
    m_chars.push_back(c);
    if (g_server && g_server->m_started) c->rwRegister();   // a server already started takes it at once
}

NimBLECharacteristic* NimBLEService::getCharacteristic(const NimBLEUUID& uuid, uint16_t instanceId) const {
    uint16_t n = 0;
    for (auto* c : m_chars)
        if (c->getUUID() == uuid && n++ == instanceId) return c;
    return nullptr;
}

NimBLECharacteristic::NimBLECharacteristic(const NimBLEUUID& uuid, uint16_t properties, uint16_t maxLen, NimBLEService* pService)
    : m_uuid(uuid), m_props(properties), m_service(pService), m_value(20, maxLen) {}

NimBLECharacteristic::~NimBLECharacteristic() {
    if (g_local) {
        auto it = std::find(g_local->begin(), g_local->end(), this);
        if (it != g_local->end()) g_local->erase(it);
    }
}

std::string NimBLECharacteristic::toString() const { return "Characteristic: uuid: " + m_uuid.toString(); }

/* the characteristic in the medium's table: live (its reads ask this server, onRead() answers) */
void NimBLECharacteristic::rwRegister() {
    ensure_lists();
    if (m_handle < 0 && rw::radio_available()) {
        CharIn in;
        memset(&in, 0, sizeof in);
        copy_str(in.svc, sizeof in.svc, m_service ? medium_uuid(m_service->getUUID()) : std::string());
        copy_str(in.chr, sizeof in.chr, medium_uuid(m_uuid));
        in.props = arduino_props(m_props) | kLive;
        m_handle = rw::radio(RW_RADIO_BLE_ADD_CHAR, &in, sizeof in, nullptr, 0);
    }

    if (std::find(g_local->begin(), g_local->end(), this) == g_local->end()) g_local->push_back(this);
    if (m_handle > 0 && m_value.length()) setValue(m_value.data(), m_value.length());
}

void NimBLECharacteristic::setValue(const uint8_t* data, size_t size) {
    if (size > m_value.max_size()) size = m_value.max_size();
    std::vector<uint8_t> copy(data, data + size);
    m_value.setValue(copy.data(), (uint16_t)copy.size());
    m_value.setTimeStamp();
    if (m_handle <= 0) return;
    static uint8_t frame[8 + 512];
    int32_t h = m_handle, notify = 0;
    memcpy(frame, &h, 4);
    memcpy(frame + 4, &notify, 4);
    memcpy(frame + 8, copy.data(), copy.size());
    rw::radio(RW_RADIO_BLE_SET_VALUE, frame, (int)(8 + copy.size()), nullptr, 0);
}

bool NimBLECharacteristic::sendValue(const uint8_t* value, size_t length, bool isNotification, uint16_t connHandle) const {
    (void)isNotification;
    (void)connHandle;
    rw::charge(rw::cost(30000.0));
    if (m_handle <= 0 || !g_server || g_server->m_peers.empty()) return false;
    const uint8_t* v = value && length ? value : m_value.data();
    size_t n = value && length ? length : m_value.length();
    if (n > 512) n = 512;
    static uint8_t frame[8 + 512];
    int32_t h = m_handle, notify = 1;
    memcpy(frame, &h, 4);
    memcpy(frame + 4, &notify, 4);
    memcpy(frame + 8, v, n);
    rw::radio(RW_RADIO_BLE_SET_VALUE, frame, (int)(8 + n), nullptr, 0);
    return true;
}

void NimBLECharacteristic::rwRead(NimBLEConnInfo& c) {
    if (m_cb) m_cb->onRead(this, c);
    setValue(m_value.data(), m_value.length());   // the answer (the version the client waits for)
}

void NimBLECharacteristic::rwWritten(const uint8_t* data, uint16_t len, NimBLEConnInfo& c) {
    m_value.setValue(data, len);
    m_value.setTimeStamp();
    if (m_cb) m_cb->onWrite(this, c);
}

void NimBLECharacteristic::rwSubscribed(bool on, NimBLEConnInfo& c) {
    uint16_t sub = on ? ((m_props & BLE_GATT_CHR_F_NOTIFY) ? 1 : 2) : 0;
    if (m_cb) m_cb->onSubscribe(this, c, sub);
}

/* ---------------------------------------------------------------- advertising data (NimBLEAdvertisementData's AD structures) */
bool NimBLEAdvertisementData::addData(const uint8_t* data, size_t length) {
    if (m_payload.size() + length > 31) return false;
    m_payload.insert(m_payload.end(), data, data + length);
    return true;
}

int NimBLEAdvertisementData::getDataLocation(uint8_t type) const {
    for (size_t i = 0; i + 1 < m_payload.size();) {
        if (m_payload[i + 1] == type) return (int)i;
        i += 1 + m_payload[i];
    }
    return -1;
}

bool NimBLEAdvertisementData::removeData(uint8_t type) {
    int at = getDataLocation(type);
    if (at < 0) return false;
    m_payload.erase(m_payload.begin() + at, m_payload.begin() + at + 1 + m_payload[at]);
    return true;
}

bool NimBLEAdvertisementData::setFlags(uint8_t flag) {
    int at = getDataLocation(0x01);
    if (at >= 0) {
        if (!flag) return removeData(0x01);
        m_payload[at + 2] = flag | 0x04;   // BLE_HS_ADV_F_BREDR_UNSUP
        return true;
    }
    uint8_t d[3] = {2, 0x01, (uint8_t)(flag | 0x04)};
    return addData(d, 3);
}

bool NimBLEAdvertisementData::setAppearance(uint16_t appearance) {
    removeData(0x19);
    uint8_t d[4] = {3, 0x19, (uint8_t)appearance, (uint8_t)(appearance >> 8)};
    return addData(d, 4);
}

bool NimBLEAdvertisementData::addTxPower() {
    removeData(0x0A);
    uint8_t d[3] = {2, 0x0A, 3};   // the ESP32's +3 dBm
    return addData(d, 3);
}

bool NimBLEAdvertisementData::setPreferredParams(uint16_t minInterval, uint16_t maxInterval) {
    removeData(0x12);
    uint8_t d[6] = {5, 0x12, (uint8_t)minInterval, (uint8_t)(minInterval >> 8), (uint8_t)maxInterval, (uint8_t)(maxInterval >> 8)};
    return addData(d, 6);
}

bool NimBLEAdvertisementData::setName(const std::string& name, bool isComplete) {
    removeData(0x08);
    removeData(0x09);
    std::vector<uint8_t> d;
    d.push_back((uint8_t)(name.length() + 1));
    d.push_back(isComplete ? 0x09 : 0x08);
    d.insert(d.end(), name.begin(), name.end());
    return addData(d.data(), d.size());
}

bool NimBLEAdvertisementData::setManufacturerData(const uint8_t* data, size_t length) {
    removeData(0xFF);
    std::vector<uint8_t> d;
    d.push_back((uint8_t)(length + 1));
    d.push_back(0xFF);
    d.insert(d.end(), data, data + length);
    return addData(d.data(), d.size());
}

bool NimBLEAdvertisementData::setURI(const std::string& uri) {
    removeData(0x24);
    std::vector<uint8_t> d;
    d.push_back((uint8_t)(uri.length() + 1));
    d.push_back(0x24);
    d.insert(d.end(), uri.begin(), uri.end());
    return addData(d.data(), d.size());
}

bool NimBLEAdvertisementData::setServices(bool complete, uint8_t size, const std::vector<NimBLEUUID>& uuids) {
    uint8_t type = size == 16 ? (complete ? 0x03 : 0x02) : size == 32 ? (complete ? 0x05 : 0x04) : (complete ? 0x07 : 0x06);
    removeData(type);
    std::vector<uint8_t> d;
    d.push_back((uint8_t)(1 + uuids.size() * size / 8));
    d.push_back(type);
    for (auto& u : uuids) {
        uint8_t f[16];
        u.full(f);
        if (size == 128) d.insert(d.end(), f, f + 16);
        else d.insert(d.end(), f + 12, f + 12 + size / 8);
    }
    return addData(d.data(), d.size());
}

bool NimBLEAdvertisementData::addServiceUUID(const NimBLEUUID& serviceUUID) {
    uint8_t size = serviceUUID.bitSize();
    uint8_t type = size == 16 ? 0x03 : size == 32 ? 0x05 : 0x07;
    std::vector<NimBLEUUID> list;
    int at = getDataLocation(type);
    if (at >= 0) {
        int n = (m_payload[at] - 1) / (size / 8);
        for (int k = 0; k < n; k++) list.emplace_back(&m_payload[at + 2 + k * (size / 8)], size / 8);
    }
    for (auto& u : list)
        if (u == serviceUUID) return true;
    list.push_back(serviceUUID);
    return setServices(true, size, list);
}

bool NimBLEAdvertisementData::removeServiceUUID(const NimBLEUUID& serviceUUID) {
    uint8_t size = serviceUUID.bitSize();
    uint8_t type = size == 16 ? 0x03 : size == 32 ? 0x05 : 0x07;
    int at = getDataLocation(type);
    if (at < 0) return false;
    std::vector<NimBLEUUID> list;
    int n = (m_payload[at] - 1) / (size / 8);
    for (int k = 0; k < n; k++) {
        NimBLEUUID u(&m_payload[at + 2 + k * (size / 8)], size / 8);
        if (!(u == serviceUUID)) list.push_back(u);
    }
    removeData(type);
    return list.empty() ? true : setServices(true, size, list);
}

bool NimBLEAdvertisementData::removeServices() {
    for (uint8_t t : {0x02, 0x03, 0x04, 0x05, 0x06, 0x07}) removeData(t);
    return true;
}

bool NimBLEAdvertisementData::setCompleteServices(const NimBLEUUID& uuid) { return setServices(true, uuid.bitSize(), {uuid}); }

bool NimBLEAdvertisementData::setPartialServices(const NimBLEUUID& uuid) { return setServices(false, uuid.bitSize(), {uuid}); }

bool NimBLEAdvertisementData::setServiceData(const NimBLEUUID& uuid, const uint8_t* data, size_t length) {
    uint8_t size = uuid.bitSize();
    uint8_t type = size == 16 ? 0x16 : size == 32 ? 0x20 : 0x21;
    removeData(type);
    uint8_t f[16];
    uuid.full(f);
    std::vector<uint8_t> d;
    d.push_back((uint8_t)(1 + size / 8 + length));
    d.push_back(type);
    if (size == 128) d.insert(d.end(), f, f + 16);
    else d.insert(d.end(), f + 12, f + 12 + size / 8);
    d.insert(d.end(), data, data + length);
    return addData(d.data(), d.size());
}

std::string NimBLEAdvertisementData::toString() const {
    std::string s;
    char b[4];
    for (uint8_t x : m_payload) {
        snprintf(b, sizeof b, "%02x ", x);
        s += b;
    }
    return s;
}

/* ---------------------------------------------------------------- advertising */
NimBLEAdvertising::NimBLEAdvertising() { m_adv.setFlags(0x02); }   // BLE_HS_ADV_F_DISC_GEN (with BR/EDR not supported)

bool NimBLEAdvertising::setDiscoverableMode(uint8_t mode) {
    m_adv.setFlags(mode == 1 ? 0x01 : mode == 2 ? 0x02 : 0);
    return refresh();
}

bool NimBLEAdvertising::reset() {
    stop();
    m_adv = NimBLEAdvertisementData();
    m_scan = NimBLEAdvertisementData();
    m_adv.setFlags(0x02);
    m_scanResp = false;
    m_min = m_max = 0;
    return true;
}

bool NimBLEAdvertising::refresh() {
    if (!rw::radio_available() || !g_init) return true;
    AdvRawIn in;
    memset(&in, 0, sizeof in);
    in.on = m_on ? 1 : 0;
    // NimBLE's default range 30–60 ms (BLE_GAP_ADV_FAST_INTERVAL1): its lower end; else the sketch's (0.625 ms units)
    in.interval_us = m_min ? (int32_t)(m_min * 625) : 30000;
    in.connectable = m_connectable ? 1 : 0;
    auto a = m_adv.getPayload();
    in.adv_len = (uint8_t)std::min<size_t>(31, a.size());
    memcpy(in.adv, a.data(), in.adv_len);
    if (m_scanResp) {
        auto s = m_scan.getPayload();
        in.sr_len = (uint8_t)std::min<size_t>(31, s.size());
        memcpy(in.sr, s.data(), in.sr_len);
    }
    rw::radio(RW_RADIO_BLE_ADV_RAW, &in, sizeof in, nullptr, 0);
    return true;
}

bool NimBLEAdvertising::start(uint32_t duration, const NimBLEAddress*) {
    if (!g_init) return false;
    rw::charge(rw::cost(2000000.0));
    if (g_server && !g_server->m_started) g_server->start();   // NimBLE starts the server's GATT with the advertising
    if (g_server && g_server->m_peers.size() >= 3) return false;   // no room for another connection
    m_on = true;
    m_until = duration ? rw::now_ns() + (uint64_t)duration * 1000000ull : 0;
    ensure_task();
    return refresh();
}

bool NimBLEAdvertising::stop() {
    m_on = false;
    m_until = 0;
    return refresh();
}

void NimBLEAdvertising::rwStopped(bool) {
    m_on = false;   // a connection ends connectable advertising (the medium stopped it)
    m_until = 0;
}

void NimBLEAdvertising::rwTimeout() {
    stop();
    if (m_cb) m_cb(this);
}

/* ---------------------------------------------------------------- scanning */
int NimBLEAdvertisedDevice::count(uint8_t type) const { return (int)ad_all(m_payload, type).size(); }

std::string NimBLEAdvertisedDevice::payloadOf(uint8_t type, uint8_t index) const {
    auto all = ad_all(m_payload, type);
    return index < all.size() ? all[index] : std::string();
}

std::string NimBLEAdvertisedDevice::getName() const {
    std::string n = payloadOf(0x09, 0);
    return n.empty() ? payloadOf(0x08, 0) : n;
}

uint8_t NimBLEAdvertisedDevice::getAdvFlags() const {
    std::string f = payloadOf(0x01, 0);
    return f.empty() ? 0 : (uint8_t)f[0];
}

uint16_t NimBLEAdvertisedDevice::getAppearance() const {
    std::string a = payloadOf(0x19, 0);
    return a.size() >= 2 ? (uint16_t)((uint8_t)a[0] | (uint8_t)a[1] << 8) : 0;
}

uint16_t NimBLEAdvertisedDevice::getAdvInterval() const {
    std::string a = payloadOf(0x1A, 0);
    return a.size() >= 2 ? (uint16_t)((uint8_t)a[0] | (uint8_t)a[1] << 8) : 0;
}

uint16_t NimBLEAdvertisedDevice::getMinInterval() const {
    std::string a = payloadOf(0x12, 0);
    return a.size() >= 2 ? (uint16_t)((uint8_t)a[0] | (uint8_t)a[1] << 8) : 0;
}

uint16_t NimBLEAdvertisedDevice::getMaxInterval() const {
    std::string a = payloadOf(0x12, 0);
    return a.size() >= 4 ? (uint16_t)((uint8_t)a[2] | (uint8_t)a[3] << 8) : 0;
}

int8_t NimBLEAdvertisedDevice::getTXPower() const {
    std::string a = payloadOf(0x0A, 0);
    return a.empty() ? -99 : (int8_t)a[0];
}

NimBLEScan* NimBLEAdvertisedDevice::getScan() const { return g_scan; }

uint8_t NimBLEAdvertisedDevice::getServiceUUIDCount() const {
    int n = 0;
    for (uint8_t t : {0x02, 0x03}) for (auto& s : ad_all(m_payload, t)) n += (int)s.size() / 2;
    for (uint8_t t : {0x04, 0x05}) for (auto& s : ad_all(m_payload, t)) n += (int)s.size() / 4;
    for (uint8_t t : {0x06, 0x07}) for (auto& s : ad_all(m_payload, t)) n += (int)s.size() / 16;
    return (uint8_t)n;
}

NimBLEUUID NimBLEAdvertisedDevice::getServiceUUID(uint8_t index) const {
    std::vector<NimBLEUUID> list;
    for (uint8_t t : {0x02, 0x03, 0x04, 0x05, 0x06, 0x07}) {
        size_t w = t <= 0x03 ? 2 : t <= 0x05 ? 4 : 16;
        for (auto& s : ad_all(m_payload, t))
            for (size_t k = 0; k + w <= s.size(); k += w) list.emplace_back((const uint8_t*)s.data() + k, w);
    }
    return index < list.size() ? list[index] : NimBLEUUID();
}

bool NimBLEAdvertisedDevice::isAdvertisingService(const NimBLEUUID& uuid) const {
    for (uint8_t i = 0; i < getServiceUUIDCount(); i++)
        if (getServiceUUID(i) == uuid) return true;
    return false;
}

uint8_t NimBLEAdvertisedDevice::getServiceDataCount() const { return (uint8_t)(count(0x16) + count(0x20) + count(0x21)); }

std::string NimBLEAdvertisedDevice::getServiceData(uint8_t index) const {
    std::vector<std::string> all;
    for (uint8_t t : {0x16, 0x20, 0x21}) {
        size_t w = t == 0x16 ? 2 : t == 0x20 ? 4 : 16;
        for (auto& s : ad_all(m_payload, t)) all.push_back(s.size() > w ? s.substr(w) : std::string());
    }
    return index < all.size() ? all[index] : std::string();
}

std::string NimBLEAdvertisedDevice::getServiceData(const NimBLEUUID& uuid) const {
    for (uint8_t t : {0x16, 0x20, 0x21}) {
        size_t w = t == 0x16 ? 2 : t == 0x20 ? 4 : 16;
        for (auto& s : ad_all(m_payload, t))
            if (s.size() >= w && NimBLEUUID((const uint8_t*)s.data(), w) == uuid) return s.substr(w);
    }
    return std::string();
}

NimBLEUUID NimBLEAdvertisedDevice::getServiceDataUUID(uint8_t index) const {
    std::vector<NimBLEUUID> all;
    for (uint8_t t : {0x16, 0x20, 0x21}) {
        size_t w = t == 0x16 ? 2 : t == 0x20 ? 4 : 16;
        for (auto& s : ad_all(m_payload, t))
            if (s.size() >= w) all.emplace_back((const uint8_t*)s.data(), w);
    }
    return index < all.size() ? all[index] : NimBLEUUID();
}

std::string NimBLEAdvertisedDevice::toString() const {
    std::string s = "Address: " + m_address.toString();
    if (haveName()) s += ", Name: " + getName();
    if (haveServiceUUID()) s += ", serviceUUID: " + getServiceUUID().toString();
    char b[32];
    snprintf(b, sizeof b, ", rssi: %d", m_rssi);
    return s + b;
}

bool NimBLEScan::start(uint32_t duration, bool isContinue, bool restart) {
    if (!g_init) return false;
    if (m_scanning && !restart) return true;
    if (!isContinue) clearResults();
    m_scanning = true;
    m_start = m_last = rw::now_ns();
    m_end = duration ? m_start + (uint64_t)duration * 1000000ull : 0;
    ensure_task();
    return true;
}

bool NimBLEScan::stop() {
    if (!m_scanning) return true;
    m_scanning = false;
    if (m_cb) m_cb->onScanEnd(m_results, 0);
    return true;
}

void NimBLEScan::clearResults() {
    for (auto* d : m_results.m_devices) delete d;
    m_results.m_devices.clear();
}

void NimBLEScan::erase(const NimBLEAddress& address) {
    auto& v = m_results.m_devices;
    for (size_t i = 0; i < v.size(); i++) {
        if (v[i]->getAddress() != address) continue;
        delete v[i];
        v.erase(v.begin() + i);
        return;
    }
}

NimBLEScanResults NimBLEScan::getResults(uint32_t duration, bool is_continue) {
    if (!start(duration, is_continue)) return m_results;
    // blocks until the scan's end (the host task reports meanwhile)
    while (m_scanning) wait(kPoll);
    return m_results;
}

void NimBLEScan::slice(uint64_t from, uint64_t to) {
    static uint8_t buf[4 + 32 * sizeof(rw_ble_air)];
    ScanAirIn in = {from, to, m_active ? 1 : 0};
    int n = rw::radio(RW_RADIO_BLE_SCAN_AIR, &in, sizeof in, buf, sizeof buf);
    if (n <= 0) return;
    if (n > 32) n = 32;
    for (int i = 0; i < n && m_scanning; i++) {
        rw_ble_air r;
        memcpy(&r, buf + 4 + i * sizeof(rw_ble_air), sizeof r);
        NimBLEAddress addr = NimBLEAddress::fromMsbFirst(r.addr);
        NimBLEAdvertisedDevice* d = nullptr;
        for (auto* x : m_results.m_devices)
            if (x->getAddress() == addr) d = x;
        bool fresh = d == nullptr;
        if (fresh) {
            if (m_results.m_devices.size() >= m_max) continue;
            d = new NimBLEAdvertisedDevice();
            d->m_address = addr;
            m_results.m_devices.push_back(d);
        }

        d->m_rssi = r.rssi;
        d->m_advType = r.connectable ? 0 : r.sr_len ? 2 : 3;
        d->m_payload.assign(r.adv, r.adv + r.adv_len);
        if (r.sr_len) d->m_payload.insert(d->m_payload.end(), r.sr, r.sr + r.sr_len);
        d->m_haveResponse = r.sr_len > 0;
        if (fresh && m_cb) m_cb->onDiscovered(d);
        if ((fresh || m_wantDuplicates || !m_dupFilter) && m_cb) m_cb->onResult(d);   // the duplicate filter: once a scan
    }
}

void NimBLEScan::rwPoll(uint64_t now) {
    if (!m_scanning) return;
    uint64_t until = m_end && now > m_end ? m_end : now;
    uint64_t itvl = m_interval ? (uint64_t)m_interval * 1000000ull : kScanDefault;
    uint64_t win = m_window ? (uint64_t)m_window * 1000000ull : kScanDefault;
    if (win > itvl) win = itvl;
    for (uint64_t k = (m_last - m_start) / itvl; m_scanning; k++) {
        uint64_t ws = m_start + k * itvl, we = ws + win;
        if (ws >= until) break;
        uint64_t a = ws > m_last ? ws : m_last, b = we < until ? we : until;
        if (a < b) slice(a, b);
    }
    m_last = until;
    if (m_scanning && m_end && now >= m_end) {
        m_scanning = false;
        if (m_cb) m_cb->onScanEnd(m_results, 0);
    }
}

/* ---------------------------------------------------------------- the client */
bool NimBLEClient::connect(const NimBLEAdvertisedDevice* device, bool deleteAttributes, bool asyncConnect, bool exchangeMTU) {
    if (!device) return false;
    return connect(device->getAddress(), deleteAttributes, asyncConnect, exchangeMTU);
}

bool NimBLEClient::connect(const NimBLEAddress& address, bool deleteAttributes, bool, bool exchangeMTU) {
    if (!g_init) return false;
    if (isConnected()) return true;
    m_peer = address;
    if (deleteAttributes) deleteServices();
    if (!rw::radio_available()) {
        wait((uint64_t)m_timeoutMs * 1000000ull);
        m_lastError = 13;   // BLE_HS_ETIMEOUT
        if (m_cb) m_cb->onConnectFail(this, m_lastError);
        return false;
    }

    // the initiator connects on the peripheral's next advertisement it hears, until the timeout
    uint8_t a[6];
    address.msbFirst(a);
    uint64_t deadline = rw::now_ns() + (uint64_t)m_timeoutMs * 1000000ull;
    int c = -1;
    while ((c = rw::radio(RW_RADIO_BLE_CONNECT, a, 6, nullptr, 0)) <= 0 && rw::now_ns() < deadline) wait(5000000ull);
    if (c <= 0) {
        m_lastError = 13;
        if (m_cb) m_cb->onConnectFail(this, m_lastError);
        return false;
    }

    m_conn = c;
    wait(kInterval);                     // the connection's first events
    if (exchangeMTU) wait(kInterval);    // NimBLE's MTU exchange before connect() returns
    if (m_cb) m_cb->onConnect(this);
    return true;
}

bool NimBLEClient::disconnect(uint8_t) {
    if (!isConnected()) return false;
    int32_t c = m_conn;
    rw::radio(RW_RADIO_BLE_DISCONNECT, &c, sizeof c, nullptr, 0);
    return true;
}

int NimBLEClient::getRssi() const { return isConnected() ? m_rssi : 0; }

std::string NimBLEClient::toString() const { return "Peer address: " + m_peer.toString(); }

NimBLEConnInfo NimBLEClient::getConnInfo() const {
    NimBLEConnInfo i;
    i.m_addr = m_peer;
    i.m_handle = getConnHandle();
    i.m_master = true;
    return i;
}

/* the server's table over the medium (its services and characteristics), once it is known */
bool NimBLEClient::rwTable(std::vector<std::pair<std::string, std::pair<std::string, std::pair<int, uint32_t>>>>& out) {
    out.clear();
    if (!isConnected()) return false;
    static uint8_t buf[32 * sizeof(rw_ble_char)];
    int32_t c = m_conn;
    int n = rw::radio(RW_RADIO_BLE_LIST_CHARS, &c, sizeof c, buf, sizeof buf);
    for (int tries = 0; n == -2 && tries < 133; tries++) {   // a server whose table is still being found: up to 2 s
        wait(kInterval);
        n = rw::radio(RW_RADIO_BLE_LIST_CHARS, &c, sizeof c, buf, sizeof buf);
    }
    if (n < 0) return false;
    for (int i = 0; i < n && i < 32; i++) {
        rw_ble_char r;
        memcpy(&r, buf + i * sizeof(rw_ble_char), sizeof r);
        r.svc[39] = 0;
        r.chr[39] = 0;
        out.push_back({r.svc, {r.chr, {r.handle, r.props}}});
    }
    return true;
}

NimBLERemoteService* NimBLEClient::getService(const NimBLEUUID& uuid) {
    for (auto* s : m_services)
        if (s->getUUID() == uuid) return s;
    std::vector<std::pair<std::string, std::pair<std::string, std::pair<int, uint32_t>>>> table;
    if (!rwTable(table)) return nullptr;
    wait(2 * kInterval);   // Find By Type Value: its response, and the request that finds nothing more
    for (auto& t : table) {
        if (!(from_medium(t.first.c_str()) == uuid)) continue;
        auto* s = new NimBLERemoteService();
        s->m_client = this;
        s->m_uuid = from_medium(t.first.c_str());
        m_services.push_back(s);
        return s;
    }
    return nullptr;
}

const std::vector<NimBLERemoteService*>& NimBLEClient::getServices(bool refresh) {
    if (refresh) deleteServices();
    if (!m_services.empty()) return m_services;
    std::vector<std::pair<std::string, std::pair<std::string, std::pair<int, uint32_t>>>> table;
    if (!rwTable(table)) return m_services;
    for (auto& t : table) {
        NimBLEUUID u = from_medium(t.first.c_str());
        bool have = false;
        for (auto* s : m_services) have |= s->getUUID() == u;
        if (have) continue;
        auto* s = new NimBLERemoteService();
        s->m_client = this;
        s->m_uuid = u;
        m_services.push_back(s);
    }
    wait((uint64_t)(m_services.size() + 1) * kInterval);   // Read By Group Type: a response per service, and the last request
    return m_services;
}

bool NimBLEClient::discoverAttributes() {
    deleteServices();
    for (auto* s : getServices()) s->getCharacteristics();
    return isConnected();
}

NimBLERemoteCharacteristic* NimBLEClient::getCharacteristic(uint16_t handle) {
    for (auto* s : m_services)
        for (auto* c : s->m_chars)
            if (c->getHandle() == handle) return c;
    return nullptr;
}

void NimBLEClient::deleteServices() {
    for (auto* s : m_services) {
        for (auto* c : s->m_chars) {
            if (g_remote) {
                auto it = std::find(g_remote->begin(), g_remote->end(), c);
                if (it != g_remote->end()) g_remote->erase(it);
            }
            delete c;
        }
        delete s;
    }
    m_services.clear();
}

size_t NimBLEClient::deleteService(const NimBLEUUID& uuid) {
    for (size_t i = 0; i < m_services.size(); i++) {
        if (!(m_services[i]->getUUID() == uuid)) continue;
        for (auto* c : m_services[i]->m_chars) {
            if (g_remote) {
                auto it = std::find(g_remote->begin(), g_remote->end(), c);
                if (it != g_remote->end()) g_remote->erase(it);
            }
            delete c;
        }
        delete m_services[i];
        m_services.erase(m_services.begin() + i);
        break;
    }
    return m_services.size();
}

NimBLEAttValue NimBLEClient::getValue(const NimBLEUUID& serviceUUID, const NimBLEUUID& characteristicUUID) {
    NimBLERemoteService* s = getService(serviceUUID);
    return s ? s->getValue(characteristicUUID) : NimBLEAttValue();
}

bool NimBLEClient::setValue(const NimBLEUUID& serviceUUID, const NimBLEUUID& characteristicUUID, const NimBLEAttValue& value, bool response) {
    NimBLERemoteService* s = getService(serviceUUID);
    NimBLERemoteCharacteristic* c = s ? s->getCharacteristic(characteristicUUID) : nullptr;
    return c && c->writeValue(value.data(), value.length(), response);
}

NimBLERemoteCharacteristic* NimBLERemoteService::getCharacteristic(const NimBLEUUID& uuid) {
    for (auto* c : m_chars)
        if (c->getUUID() == uuid) return c;
    if (!m_client || !m_client->isConnected()) return nullptr;
    FindIn in;
    memset(&in, 0, sizeof in);
    in.conn = m_client->m_conn;
    copy_str(in.svc, sizeof in.svc, medium_uuid(m_uuid));
    copy_str(in.chr, sizeof in.chr, medium_uuid(uuid));
    FindOut out = {-1, 0};
    int h = rw::radio(RW_RADIO_BLE_FIND_CHAR, &in, sizeof in, &out, sizeof out);
    for (int tries = 0; h == -2 && tries < 133; tries++) {
        wait(kInterval);
        h = rw::radio(RW_RADIO_BLE_FIND_CHAR, &in, sizeof in, &out, sizeof out);
    }
    wait(2 * kInterval);   // Read By Type (its characteristic) and the request that finds nothing more
    if (h < 0) return nullptr;
    auto* c = new NimBLERemoteCharacteristic();
    c->m_service = this;
    c->m_uuid = uuid;
    c->m_handle = (uint16_t)out.handle;
    c->m_props = nimble_props(out.props);
    m_chars.push_back(c);
    ensure_lists();
    g_remote->push_back(c);
    return c;
}

const std::vector<NimBLERemoteCharacteristic*>& NimBLERemoteService::getCharacteristics(bool refresh) {
    if (refresh) {
        for (auto* c : m_chars) {
            if (g_remote) {
                auto it = std::find(g_remote->begin(), g_remote->end(), c);
                if (it != g_remote->end()) g_remote->erase(it);
            }
            delete c;
        }
        m_chars.clear();
        m_all = false;
    }
    if (m_all || !m_client) return m_chars;
    std::vector<std::pair<std::string, std::pair<std::string, std::pair<int, uint32_t>>>> table;
    if (!m_client->rwTable(table)) return m_chars;
    int found = 0;
    for (auto& t : table) {
        if (!(from_medium(t.first.c_str()) == m_uuid)) continue;
        NimBLEUUID u = from_medium(t.second.first.c_str());
        bool have = false;
        for (auto* c : m_chars) have |= c->getUUID() == u;
        found++;
        if (have) continue;
        auto* c = new NimBLERemoteCharacteristic();
        c->m_service = this;
        c->m_uuid = u;
        c->m_handle = (uint16_t)t.second.second.first;
        c->m_props = nimble_props(t.second.second.second);
        m_chars.push_back(c);
        ensure_lists();
        g_remote->push_back(c);
    }
    wait((uint64_t)(found + 1) * kInterval);   // Read By Type: a response per characteristic, and the last request
    m_all = true;
    return m_chars;
}

NimBLEAttValue NimBLERemoteService::getValue(const NimBLEUUID& characteristicUuid) {
    NimBLERemoteCharacteristic* c = getCharacteristic(characteristicUuid);
    return c ? c->readValue() : NimBLEAttValue();
}

bool NimBLERemoteService::setValue(const NimBLEUUID& characteristicUuid, const NimBLEAttValue& value) {
    NimBLERemoteCharacteristic* c = getCharacteristic(characteristicUuid);
    return c && c->writeValue(value.data(), value.length());
}

NimBLEClient* NimBLERemoteCharacteristic::getClient() const { return m_service ? m_service->m_client : nullptr; }

std::string NimBLERemoteCharacteristic::toString() const {
    char b[96];
    snprintf(b, sizeof b, "Characteristic: uuid: %s, handle: %u 0x%04x", m_uuid.toString().c_str(), m_handle, m_handle);
    return b;
}

NimBLEAttValue NimBLERemoteCharacteristic::readValue(time_t* timestamp) {
    NimBLEClient* cl = getClient();
    if (!cl || !cl->isConnected()) return m_value;
    int32_t in[2] = {cl->m_conn, m_handle};
    // a Read Request: the server's app answers (its onRead()), at a connection event (up to 300 ms); a fixed value at once
    int version = rw::radio(RW_RADIO_BLE_READ_REQUEST, in, sizeof in, nullptr, 0);
    wait(kInterval);
    if (version >= 0)
        for (int tries = 0; tries < 20 && rw::radio(RW_RADIO_BLE_VALUE_VERSION, in, sizeof in, nullptr, 0) == version; tries++) wait(kInterval);
    static uint8_t buf[512];
    int n = rw::radio(RW_RADIO_BLE_READ, in, sizeof in, buf, sizeof buf);
    if (n >= 0) {
        m_value.setValue(buf, (uint16_t)n);
        m_value.setTimeStamp();
    }
    if (timestamp) *timestamp = m_value.getTimeStamp();
    return m_value;
}

bool NimBLERemoteCharacteristic::writeValue(const uint8_t* data, size_t length, bool response) {
    NimBLEClient* cl = getClient();
    if (!cl || !cl->isConnected()) return false;
    static uint8_t frame[8 + 512];
    if (length > 512) length = 512;
    int32_t c = cl->m_conn, h = m_handle;
    memcpy(frame, &c, 4);
    memcpy(frame + 4, &h, 4);
    if (data && length) memcpy(frame + 8, data, length);
    int rc = rw::radio(RW_RADIO_BLE_WRITE, frame, (int)(8 + length), nullptr, 0);
    if (response) wait(kInterval);   // the Write Response
    return rc == 0;
}

bool NimBLERemoteCharacteristic::subscribe(bool notifications, const notify_callback notifyCallback, bool response) {
    NimBLEClient* cl = getClient();
    if (!cl || !cl->isConnected()) return false;
    if (notifications ? !canNotify() : !canIndicate()) return false;
    m_notify = notifyCallback;
    m_listening = true;
    int32_t in[3] = {cl->m_conn, m_handle, 1};
    wait(kInterval);   // the CCCD found (its descriptors discovered)
    bool ok = rw::radio(RW_RADIO_BLE_SUBSCRIBE, in, sizeof in, nullptr, 0) == 0;
    if (response) wait(kInterval);   // its Write Response
    return ok;
}

bool NimBLERemoteCharacteristic::unsubscribe(bool response) {
    NimBLEClient* cl = getClient();
    m_listening = false;
    m_notify = nullptr;
    if (!cl || !cl->isConnected()) return false;
    int32_t in[3] = {cl->m_conn, m_handle, 0};
    bool ok = rw::radio(RW_RADIO_BLE_SUBSCRIBE, in, sizeof in, nullptr, 0) == 0;
    if (response) wait(kInterval);
    return ok;
}

#endif
