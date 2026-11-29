/* [pico-w] Arduino-Pico's BTstackLib over the radio medium (see BTstackLib.h). */
#ifdef ROBOTWIN_RP2040
#include "Arduino.h"
#include "BTstackLib.h"
#include "rw_internal.h"

void rw_hal_set_bt(unsigned user, bool on);

namespace {

const uint64_t kInterval = 15000000ull;       // the medium's connection interval (BleConnection.IntervalS)
const uint64_t kPoll = 2000000ull;            // BTstack's context, here every 2 ms
const uint64_t kScanInterval = 300000000ull;  // BTstack's default scan: 0x1e0 × 0.625 ms, active
const uint64_t kScanWindow = 30000000ull;     //                        0x30 × 0.625 ms
const uint64_t kReadGiveUp = 300000000ull;    // a live server that does not answer: the value as it is
const uint64_t kTableGiveUp = 2000000000ull;  // a server whose table is still being found
const int kAclBuffers = 8;                    // the BCM4343x family's HCI buffers (1021:8)
const int kMtu = ATT_DEFAULT_MTU;
const int kMaxLocal = 24;
const int kMaxClients = 4;
const int kMaxServer = 4;
const int kMaxListen = 16;
const int kMaxTable = 32;
const uint32_t kLive = 0x80000000u;           // RW_RADIO_BLE_ADD_CHAR: its server answers reads

#pragma pack(push, 1)
struct CharIn {
    char svc[40];
    char chr[40];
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

/* the library's own globals (BTstackLib.cpp) */
enum gattAction_t { gattActionWrite, gattActionSubscribe, gattActionUnsubscribe, gattActionServiceQuery, gattActionCharacteristicQuery, gattActionRead };
gattAction_t g_action;

void (*bleAdvertismentCallback)(BLEAdvertisement*);
void (*bleDeviceConnectedCallback)(BLEStatus, BLEDevice*);
void (*bleDeviceDisconnectedCallback)(BLEDevice*);
void (*gattServiceDiscoveredCallback)(BLEStatus, BLEDevice*, BLEService*);
void (*gattCharacteristicDiscoveredCallback)(BLEStatus, BLEDevice*, BLECharacteristic*);
void (*gattCharacteristicNotificationCallback)(BLEDevice*, uint16_t, uint8_t*, uint16_t);
void (*gattCharacteristicIndicationCallback)(BLEDevice*, uint16_t, uint8_t*, uint16_t);
void (*gattCharacteristicReadCallback)(BLEStatus, BLEDevice*, uint8_t*, uint16_t);
void (*gattCharacteristicWrittenCallback)(BLEStatus, BLEDevice*);
void (*gattCharacteristicSubscribedCallback)(BLEStatus, BLEDevice*);
void (*gattCharacteristicUnsubscribedCallback)(BLEStatus, BLEDevice*);
uint16_t (*gattReadCallback)(uint16_t, uint8_t*, uint16_t);
int (*gattWriteCallback)(uint16_t, uint8_t*, uint16_t);

/* the ATT server's table: the medium's handle is the value's, its CCCD the next */
struct Local {
    uint16_t handle;
    uint16_t flags;
};
Local g_local[kMaxLocal];
int g_local_count;
uint8_t g_service[16];
bool g_have_service;
uint16_t g_next_handle;  // a lone board's handles (no radio): BTstack's own numbering

/* the peripheral */
bool g_setup;
bool g_task;
bool g_adv_on;
uint8_t g_adv[31];
uint8_t g_adv_len;
uint8_t g_sr[31];
uint8_t g_sr_len;
int g_server[kMaxServer];   // connections a central opened to us
uint8_t g_mac[6];

/* the central */
bool g_scan_on;
uint64_t g_scan_start;
uint64_t g_scan_last;
bool g_connecting;
uint8_t g_conn_addr[6];
uint64_t g_conn_deadline;   // 0: no timer

int g_acl_used;
uint64_t g_acl_epoch;

enum { OP_NONE, OP_SERVICES, OP_CHARS, OP_READ, OP_WRITE, OP_CCCD };

struct Listen {
    uint16_t handle;
};

struct Client {
    int conn;          // the medium's connection id (0: free)
    bool busy;
    bool mtu_done;
    int op;
    int stage;
    uint64_t due;
    uint64_t since;
    uint16_t handle;
    uint16_t cfg;
    uint16_t len;
    uint8_t data[kMtu];
    int version;
    gatt_client_service_t svc;
    rw_ble_char table[kMaxTable];
    int table_n;
    int item[kMaxTable];  // the services or characteristics to report, in order
    int items;
    int next;             // the next one to report
    Listen listen[kMaxListen];
    int listens;
};
Client g_clients[kMaxClients];

/* ---------------------------------------------------------------- helpers */
const uint8_t kBase[16] = {0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0x80, 0x5F, 0x9B, 0x34, 0xFB};

int nibble(char c) { return c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1; }
char hexchar(int v) { return (char)(v < 10 ? '0' + v : 'A' + v - 10); }

/* A UUID the medium carries ("180d", "0x180D", the full form, 32 bits) as BTstack's 16 bytes, most significant first. */
bool parse_uuid(const char* s, uint8_t out[16]) {
    char hex[33];
    int n = 0;
    for (const char* p = s; *p && n < 32; p++) {
        if (p[0] == '0' && (p[1] == 'x' || p[1] == 'X')) {
            p++;
            continue;
        }
        if (nibble(*p) >= 0) hex[n++] = *p;
    }
    hex[n] = 0;
    if (n == 4 || n == 8) {
        uint32_t v = (uint32_t)strtoul(hex, nullptr, 16);
        memcpy(out, kBase, 16);
        out[0] = (uint8_t)(v >> 24);
        out[1] = (uint8_t)(v >> 16);
        out[2] = (uint8_t)(v >> 8);
        out[3] = (uint8_t)v;
        return true;
    }
    if (n != 32) return false;
    for (int i = 0; i < 16; i++) out[i] = (uint8_t)(nibble(hex[2 * i]) << 4 | nibble(hex[2 * i + 1]));
    return true;
}

void uuid_text(const uint8_t u[16], char* out, size_t size) {
    snprintf(out, size, "%02x%02x%02x%02x-%02x%02x-%02x%02x-%02x%02x-%02x%02x%02x%02x%02x%02x", u[0], u[1], u[2], u[3], u[4], u[5], u[6], u[7],
             u[8], u[9], u[10], u[11], u[12], u[13], u[14], u[15]);
}

/* Arduino's property bits (the medium's) from ATT's and back (Esp32HciController's mapping). */
uint32_t arduino_props(uint16_t p) {
    return ((p & ATT_PROPERTY_READ) ? 1u : 0u) | ((p & ATT_PROPERTY_WRITE) ? 2u : 0u) | ((p & ATT_PROPERTY_NOTIFY) ? 4u : 0u) |
           ((p & ATT_PROPERTY_BROADCAST) ? 8u : 0u) | ((p & ATT_PROPERTY_INDICATE) ? 16u : 0u) | ((p & ATT_PROPERTY_WRITE_WITHOUT_RESPONSE) ? 32u : 0u);
}

uint16_t att_props(uint32_t p) {
    return (uint16_t)(((p & 1) ? ATT_PROPERTY_READ : 0) | ((p & 2) ? ATT_PROPERTY_WRITE : 0) | ((p & 4) ? ATT_PROPERTY_NOTIFY : 0) |
                      ((p & 8) ? ATT_PROPERTY_BROADCAST : 0) | ((p & 16) ? ATT_PROPERTY_INDICATE : 0) | ((p & 32) ? ATT_PROPERTY_WRITE_WITHOUT_RESPONSE : 0));
}

Client* client(int conn) {
    if (conn <= 0) return nullptr;
    for (auto& c : g_clients)
        if (c.conn == conn) return &c;
    return nullptr;
}

Local* local(int handle) {
    for (int i = 0; i < g_local_count; i++)
        if (g_local[i].handle == handle) return &g_local[i];
    return nullptr;
}

bool is_server(int conn) {
    for (int c : g_server)
        if (c == conn && conn > 0) return true;
    return false;
}

/* One of the controller's ACL buffers; they all come back at each connection event. */
bool take_acl() {
    uint64_t epoch = rw::now_ns() / kInterval;
    if (epoch != g_acl_epoch) {
        g_acl_epoch = epoch;
        g_acl_used = 0;
    }

    if (g_acl_used >= kAclBuffers) return false;
    g_acl_used++;
    return true;
}

void set_value(uint16_t handle, const uint8_t* data, uint16_t len, bool notify) {
    if (!rw::radio_available()) return;
    static uint8_t frame[8 + 512];
    if (len > 512) len = 512;
    int32_t h = handle, n = notify ? 1 : 0;
    memcpy(frame, &h, 4);
    memcpy(frame + 4, &n, 4);
    if (data && len) memcpy(frame + 8, data, len);
    rw::radio(RW_RADIO_BLE_SET_VALUE, frame, (int)(8 + len), nullptr, 0);
}

void push_adv() {
    if (!rw::radio_available() || !g_setup) return;
    bool connected = false;
    for (int c : g_server) connected |= c > 0;
    AdvRawIn in;
    memset(&in, 0, sizeof in);
    in.on = g_adv_on && !connected ? 1 : 0;   // a connection stops it, its end brings it back
    in.interval_us = 30000;                    // 0x0030 × 0.625 ms
    in.connectable = 1;                        // ADV_IND
    in.adv_len = g_adv_len;
    memcpy(in.adv, g_adv, g_adv_len);
    in.sr_len = g_sr_len;
    memcpy(in.sr, g_sr, g_sr_len);
    rw::radio(RW_RADIO_BLE_ADV_RAW, &in, sizeof in, nullptr, 0);
}

uint16_t add_characteristic(UUID* uuid, uint16_t flags, const uint8_t* data, uint16_t len) {
    bool dynamic = (flags & ATT_PROPERTY_DYNAMIC) != 0;
    uint16_t handle;
    if (rw::radio_available()) {
        CharIn in;
        memset(&in, 0, sizeof in);
        uuid_text(g_service, in.svc, sizeof in.svc);
        uuid_text(uuid->getUuid(), in.chr, sizeof in.chr);
        in.props = arduino_props(flags) | (dynamic ? kLive : 0u);
        int h = rw::radio(RW_RADIO_BLE_ADD_CHAR, &in, sizeof in, nullptr, 0);
        if (h <= 0) return 0;
        handle = (uint16_t)h;
    } else {
        if (g_next_handle == 0) g_next_handle = 1;
        handle = (uint16_t)(g_next_handle + 1);   // declaration, value, [CCCD]
        g_next_handle = (uint16_t)(g_next_handle + ((flags & (ATT_PROPERTY_NOTIFY | ATT_PROPERTY_INDICATE)) ? 3 : 2));
    }

    if (g_local_count < kMaxLocal && !local(handle)) g_local[g_local_count++] = {handle, flags};
    if (!dynamic) set_value(handle, data, len, false);
    return handle;
}

/* ---------------------------------------------------------------- the GATT client */
/* gatt_client_callback's GATT_EVENT_QUERY_COMPLETE: the client is ready again first, then the action's callback. */
void complete(Client* c, uint8_t status) {
    c->busy = false;
    c->op = OP_NONE;
    BLEDevice device((hci_con_handle_t)c->conn);
    switch (g_action) {
        case gattActionWrite:
            if (gattCharacteristicWrittenCallback) gattCharacteristicWrittenCallback(status ? BLE_STATUS_OTHER_ERROR : BLE_STATUS_OK, &device);
            break;
        case gattActionSubscribe:
            if (gattCharacteristicSubscribedCallback) gattCharacteristicSubscribedCallback(status ? BLE_STATUS_OTHER_ERROR : BLE_STATUS_OK, &device);
            break;
        case gattActionUnsubscribe:
            if (gattCharacteristicUnsubscribedCallback) gattCharacteristicUnsubscribedCallback(status ? BLE_STATUS_OTHER_ERROR : BLE_STATUS_OK, &device);
            break;
        case gattActionServiceQuery:
            if (gattServiceDiscoveredCallback) gattServiceDiscoveredCallback(BLE_STATUS_DONE, &device, nullptr);
            break;
        case gattActionCharacteristicQuery:
            if (gattCharacteristicDiscoveredCallback) gattCharacteristicDiscoveredCallback(BLE_STATUS_DONE, &device, nullptr);
            break;
        default:
            break;
    }
}

/* A request goes out: one connection interval to its response; the connection's first is preceded by the MTU exchange. */
int start(Client* c, int op) {
    if (!c) return ERROR_CODE_UNKNOWN_CONNECTION_IDENTIFIER;
    if (c->busy) return GATT_CLIENT_IN_WRONG_STATE;
    c->busy = true;
    c->op = op;
    c->stage = 0;
    c->since = rw::now_ns();
    c->due = c->since + (c->mtu_done ? 0 : kInterval);
    c->mtu_done = true;
    return ERROR_CODE_SUCCESS;
}

bool is16(const uint8_t u[16]) { return memcmp(u + 4, kBase + 4, 12) == 0 && u[0] == 0 && u[1] == 0; }

/* The table's services (or one service's characteristics) in handle order, and how many responses carry them: MTU 23
 * holds one 128-bit or three 16-bit entries, a response only entries of one size. */
int plan(Client* c, bool services) {
    c->items = 0;
    c->next = 0;
    uint8_t seen[kMaxTable][16];
    int nseen = 0;
    for (int i = 0; i < c->table_n; i++) {
        uint8_t s[16];
        if (!parse_uuid(c->table[i].svc, s)) continue;
        if (services) {
            bool dup = false;
            for (int k = 0; k < nseen; k++) dup |= memcmp(seen[k], s, 16) == 0;
            if (dup) continue;
            memcpy(seen[nseen++], s, 16);
        } else if (memcmp(s, c->svc.uuid128, 16) != 0) {
            continue;
        }
        c->item[c->items++] = i;
    }

    int responses = 0;
    for (int i = 0; i < c->items;) {
        uint8_t u[16];
        parse_uuid(services ? c->table[c->item[i]].svc : c->table[c->item[i]].chr, u);
        bool small = is16(u);
        int per = small ? 3 : 1, run = 0;
        while (i < c->items && run < per) {
            uint8_t v[16];
            parse_uuid(services ? c->table[c->item[i]].svc : c->table[c->item[i]].chr, v);
            if (is16(v) != small) break;
            run++;
            i++;
        }
        responses++;
    }

    return responses;
}

/* A service's handles: from its first characteristic's declaration to its last one's CCCD place. */
gatt_client_service_t service_of(Client* c, int index) {
    gatt_client_service_t s;
    memset(&s, 0, sizeof s);
    parse_uuid(c->table[index].svc, s.uuid128);
    int lo = 0xffff, hi = 0;
    for (int i = 0; i < c->table_n; i++) {
        uint8_t u[16];
        if (!parse_uuid(c->table[i].svc, u) || memcmp(u, s.uuid128, 16) != 0) continue;
        if (c->table[i].handle < lo) lo = c->table[i].handle;
        if (c->table[i].handle > hi) hi = c->table[i].handle;
    }
    s.start_group_handle = (uint16_t)(lo - 1);
    s.end_group_handle = (uint16_t)(hi + 1);
    if (is16(s.uuid128)) s.uuid16 = (uint16_t)(s.uuid128[2] << 8 | s.uuid128[3]);
    return s;
}

gatt_client_characteristic_t characteristic_of(Client* c, int k) {
    gatt_client_characteristic_t ch;
    memset(&ch, 0, sizeof ch);
    const rw_ble_char& r = c->table[c->item[k]];
    parse_uuid(r.chr, ch.uuid128);
    ch.value_handle = (uint16_t)r.handle;
    ch.start_handle = (uint16_t)(r.handle - 1);
    ch.end_handle = k + 1 < c->items ? (uint16_t)(c->table[c->item[k + 1]].handle - 2) : c->svc.end_group_handle;
    ch.properties = att_props(r.props);
    if (is16(ch.uuid128)) ch.uuid16 = (uint16_t)(ch.uuid128[2] << 8 | ch.uuid128[3]);
    return ch;
}

/* Reports what one response carries (while the client is still busy, as gatt_client does). */
void report_batch(Client* c, bool services) {
    if (c->next >= c->items) return;
    uint8_t u[16];
    parse_uuid(services ? c->table[c->item[c->next]].svc : c->table[c->item[c->next]].chr, u);
    bool small = is16(u);
    int per = small ? 3 : 1;
    for (int run = 0; run < per && c->next < c->items; run++) {
        uint8_t v[16];
        parse_uuid(services ? c->table[c->item[c->next]].svc : c->table[c->item[c->next]].chr, v);
        if (is16(v) != small) break;
        BLEDevice device((hci_con_handle_t)c->conn);
        if (services) {
            BLEService s(service_of(c, c->item[c->next]));
            if (gattServiceDiscoveredCallback) gattServiceDiscoveredCallback(BLE_STATUS_OK, &device, &s);
        } else {
            BLECharacteristic ch(characteristic_of(c, c->next));
            if (gattCharacteristicDiscoveredCallback) gattCharacteristicDiscoveredCallback(BLE_STATUS_OK, &device, &ch);
        }
        c->next++;
        if (!c->busy) return;   // the connection went in a callback
    }
}

bool read_table(Client* c) {
    static uint8_t buf[kMaxTable * sizeof(rw_ble_char)];
    int32_t conn = c->conn;
    int n = rw::radio(RW_RADIO_BLE_LIST_CHARS, &conn, sizeof conn, buf, sizeof buf);
    if (n == -2) return false;
    c->table_n = 0;
    for (int i = 0; i < n && i < kMaxTable; i++) {
        memcpy(&c->table[i], buf + i * sizeof(rw_ble_char), sizeof(rw_ble_char));
        c->table[i].svc[39] = 0;
        c->table[i].chr[39] = 0;
        c->table_n++;
    }
    return true;
}

void step(Client* c, uint64_t now) {
    if (!c->busy || now < c->due) return;
    int32_t in[3] = {c->conn, c->handle, 0};
    switch (c->op) {
        case OP_SERVICES:
        case OP_CHARS: {
            bool services = c->op == OP_SERVICES;
            if (c->stage == 0) {
                // the server's table, once it is known (a stack the emulator does not watch build it is found over ATT)
                if (!read_table(c) && now - c->since < kTableGiveUp) {
                    c->due = now + kInterval;
                    return;
                }
                plan(c, services);
                c->stage = 1;
                c->due = now + kInterval;   // the first response
                return;
            }

            if (c->next < c->items) {
                report_batch(c, services);
                if (c->busy) c->due = now + kInterval;
                return;
            }

            complete(c, 0);   // the last request finds nothing more (Attribute Not Found)
            return;
        }

        case OP_READ: {
            if (c->stage == 0) {
                // a Read Request: a server whose app answers reads is asked; a fixed value is there at once
                c->version = rw::radio(RW_RADIO_BLE_READ_REQUEST, in, 8, nullptr, 0);
                c->stage = c->version >= 0 ? 1 : 2;
                c->since = now;
                c->due = now + kInterval;
                return;
            }

            if (c->stage == 1 && rw::radio(RW_RADIO_BLE_VALUE_VERSION, in, 8, nullptr, 0) == c->version && now - c->since < kReadGiveUp) {
                c->due = now + kInterval;   // its answer comes at a later connection event
                return;
            }

            static uint8_t buf[512 + 1];
            int n = rw::radio(RW_RADIO_BLE_READ, in, 8, buf, 512);
            if (n < 0) {
                complete(c, 0x01);   // invalid handle
                return;
            }

            if (n > kMtu - 1) n = kMtu - 1;   // a Read Response carries MTU − 1 bytes
            buf[n] = 0;
            BLEDevice device((hci_con_handle_t)c->conn);
            if (gattCharacteristicReadCallback) gattCharacteristicReadCallback(BLE_STATUS_OK, &device, buf, (uint16_t)n);
            if (c->busy) complete(c, 0);
            return;
        }

        case OP_WRITE: {
            if (c->stage == 0) {
                static uint8_t frame[8 + kMtu];
                int32_t conn = c->conn, h = c->handle;
                memcpy(frame, &conn, 4);
                memcpy(frame + 4, &h, 4);
                memcpy(frame + 8, c->data, c->len);
                c->cfg = rw::radio(RW_RADIO_BLE_WRITE, frame, 8 + c->len, nullptr, 0) == 0 ? 0 : 1;
                c->stage = 1;
                c->due = now + kInterval;   // the Write Response
                return;
            }

            complete(c, (uint8_t)(c->cfg ? 0x01 : 0));
            return;
        }

        case OP_CCCD: {
            if (c->stage == 0) {   // the CCCD's handle is found first
                c->stage = 1;
                c->due = now + kInterval;
                return;
            }

            if (c->stage == 1) {   // then written
                in[2] = c->cfg ? 1 : 0;
                c->version = rw::radio(RW_RADIO_BLE_SUBSCRIBE, in, sizeof in, nullptr, 0);
                c->stage = 2;
                c->due = now + kInterval;
                return;
            }

            complete(c, (uint8_t)(c->version == 0 ? 0 : 0x01));
            return;
        }

        default:
            c->busy = false;
            return;
    }
}

/* ---------------------------------------------------------------- the controller's events */
void report_air(const rw_ble_air& r, bool scan_response) {
    // GAP_EVENT_ADVERTISING_REPORT as BTstack builds it, read back by BLEAdvertisement's own constructor
    uint8_t packet[12 + LE_ADVERTISING_DATA_SIZE + 8];
    memset(packet, 0, sizeof packet);
    uint8_t len = scan_response ? r.sr_len : r.adv_len;
    if (len > LE_ADVERTISING_DATA_SIZE) len = LE_ADVERTISING_DATA_SIZE;
    packet[0] = 0xDA;
    packet[1] = (uint8_t)(10 + len);
    packet[2] = scan_response ? 4 : r.connectable ? 0 : r.sr_len ? 2 : 3;   // SCAN_RSP, ADV_IND, ADV_SCAN_IND, ADV_NONCONN_IND
    packet[3] = 0;                                                           // public address
    for (int i = 0; i < 6; i++) packet[4 + i] = r.addr[5 - i];
    packet[10] = (uint8_t)r.rssi;
    packet[11] = len;
    memcpy(packet + 12, scan_response ? r.sr : r.adv, len);
    BLEAdvertisement a(packet);
    if (bleAdvertismentCallback) bleAdvertismentCallback(&a);
}

void scan_slice(uint64_t from, uint64_t to) {
    static uint8_t buf[4 + 32 * sizeof(rw_ble_air)];
    static rw_ble_air heard[32];
    ScanAirIn in = {from, to, 1};
    int n = rw::radio(RW_RADIO_BLE_SCAN_AIR, &in, sizeof in, buf, sizeof buf);
    if (n <= 0) return;
    if (n > 32) n = 32;
    memcpy(heard, buf + 4, n * sizeof(rw_ble_air));
    for (int i = 0; i < n && g_scan_on; i++) {
        report_air(heard[i], false);
        if (heard[i].sr_len && g_scan_on) report_air(heard[i], true);
    }
}

void scan_poll(uint64_t now) {
    if (!g_scan_on) return;
    uint64_t from = g_scan_last;
    for (uint64_t k = (from - g_scan_start) / kScanInterval; g_scan_on; k++) {
        uint64_t ws = g_scan_start + k * kScanInterval, we = ws + kScanWindow;
        if (ws >= now) break;
        uint64_t a = ws > from ? ws : from, b = we < now ? we : now;
        if (a < b) scan_slice(a, b);
    }
    g_scan_last = now;
}

void connect_poll(uint64_t now) {
    if (!g_connecting) return;
    int id = rw::radio(RW_RADIO_BLE_CONNECT, g_conn_addr, 6, nullptr, 0);
    if (id > 0) {
        g_connecting = false;
        g_conn_deadline = 0;
        Client* c = nullptr;
        for (auto& s : g_clients)
            if (s.conn == 0 && !c) c = &s;
        if (!c) {
            int32_t conn = id;
            rw::radio(RW_RADIO_BLE_DISCONNECT, &conn, sizeof conn, nullptr, 0);
            if (bleDeviceConnectedCallback) bleDeviceConnectedCallback(BLE_STATUS_CONNECTION_ERROR, nullptr);
            return;
        }

        memset(c, 0, sizeof *c);
        c->conn = id;
        BLEDevice device((hci_con_handle_t)id);
        if (bleDeviceConnectedCallback) bleDeviceConnectedCallback(BLE_STATUS_OK, &device);
        return;
    }

    if (g_conn_deadline && now >= g_conn_deadline) {   // connection_timeout_handler: gap_connect_cancel()
        g_connecting = false;
        g_conn_deadline = 0;
        if (bleDeviceConnectedCallback) bleDeviceConnectedCallback(BLE_STATUS_CONNECTION_TIMEOUT, nullptr);
    }
}

void dispatch(PollOut& ev) {
    uint16_t len = ev.len < 511 ? ev.len : 511;
    switch (ev.kind) {
        case 1: {   // a notification to our client: its listeners
            Client* c = client(ev.conn);
            if (!c) break;
            ev.data[len] = 0;
            for (int i = 0; i < c->listens; i++) {
                if (c->listen[i].handle != ev.handle) continue;
                BLEDevice device((hci_con_handle_t)ev.conn);
                if (gattCharacteristicNotificationCallback) gattCharacteristicNotificationCallback(&device, (uint16_t)ev.handle, ev.data, len);
                break;
            }
            break;
        }

        case 2: {   // a client wrote: a dynamic value goes to the app (a fixed one can not be written)
            Local* l = local(ev.handle);
            if (l && (l->flags & ATT_PROPERTY_DYNAMIC) && gattWriteCallback) gattWriteCallback((uint16_t)ev.handle, ev.data, len);
            break;
        }

        case 3: {   // a central connected to us
            for (int& s : g_server)
                if (s == 0) {
                    s = ev.conn;
                    break;
                }
            BLEDevice device((hci_con_handle_t)ev.conn);
            if (bleDeviceConnectedCallback) bleDeviceConnectedCallback(BLE_STATUS_OK, &device);
            break;
        }

        case 4: {   // a disconnection, either role
            BLEDevice device((hci_con_handle_t)ev.conn);
            if (bleDeviceDisconnectedCallback) bleDeviceDisconnectedCallback(&device);
            Client* c = client(ev.conn);
            if (c) {
                bool pending = c->busy;
                if (pending) complete(c, 0x1F);   // ATT_ERROR_HCI_DISCONNECT_RECEIVED
                c->conn = 0;
                c->busy = false;
            }

            for (int& s : g_server)
                if (s == ev.conn) s = 0;
            push_adv();
            break;
        }

        case 5: {   // a client wrote a CCCD: BTstack's CCCD is dynamic, so the app's write callback sees it
            Local* l = local(ev.handle);
            if (!l || !gattWriteCallback) break;
            bool on = len > 0 && ev.data[0];
            uint8_t v[2] = {(uint8_t)(on ? ((l->flags & ATT_PROPERTY_NOTIFY) ? 1 : 2) : 0), 0};
            gattWriteCallback((uint16_t)(ev.handle + 1), v, 2);
            break;
        }

        case 6: {   // a client reads a dynamic value: asked for its length, then for MTU − 1 bytes
            Local* l = local(ev.handle);
            if (!l) break;
            uint8_t buf[kMtu - 1];
            uint16_t n = 0;
            if (gattReadCallback) {
                gattReadCallback((uint16_t)ev.handle, nullptr, 0);
                n = gattReadCallback((uint16_t)ev.handle, buf, sizeof buf);
                if (n > sizeof buf) n = sizeof buf;
            }
            set_value((uint16_t)ev.handle, buf, n, false);
            break;
        }
    }
}

/* BTstack's context: the controller's events, scanning, connecting and the GATT client, apart from loop(). */
void bt_task(void*) {
    static PollOut ev;
    for (;;) {
        for (int k = 0; k < 16; k++) {
            memset(&ev, 0, 24);
            if (rw::radio(RW_RADIO_BLE_POLL, nullptr, 0, &ev, sizeof ev - 1) != 1) break;
            dispatch(ev);
        }

        connect_poll(rw::now_ns());
        scan_poll(rw::now_ns());
        for (auto& c : g_clients) step(&c, rw::now_ns());
        rw::sleep_until(rw::now_ns() + kPoll);
    }
}

void ensure_task() {
    if (g_task || !rw::radio_available()) return;
    g_task = true;
    rw::create_task(bt_task, "btstack", 8192, nullptr, 22);
}

char g_addr_str[18];
char g_uuid_str[37];
char g_uuid16_str[5];

}  // namespace

namespace rw {
void hal_ble_reset() {
    g_action = gattActionWrite;
    bleAdvertismentCallback = nullptr;
    bleDeviceConnectedCallback = nullptr;
    bleDeviceDisconnectedCallback = nullptr;
    gattServiceDiscoveredCallback = nullptr;
    gattCharacteristicDiscoveredCallback = nullptr;
    gattCharacteristicNotificationCallback = nullptr;
    gattCharacteristicIndicationCallback = nullptr;
    gattCharacteristicReadCallback = nullptr;
    gattCharacteristicWrittenCallback = nullptr;
    gattCharacteristicSubscribedCallback = nullptr;
    gattCharacteristicUnsubscribedCallback = nullptr;
    gattReadCallback = nullptr;
    gattWriteCallback = nullptr;
    g_local_count = 0;
    memset(g_service, 0, sizeof g_service);
    g_have_service = false;
    g_next_handle = 0;
    g_setup = false;
    g_task = false;
    g_adv_on = false;
    g_adv_len = 0;
    g_sr_len = 0;
    memset(g_server, 0, sizeof g_server);
    g_scan_on = false;
    g_connecting = false;
    g_conn_deadline = 0;
    g_acl_used = 0;
    g_acl_epoch = 0;
    memset(g_clients, 0, sizeof g_clients);
}
}  // namespace rw

/* ---------------------------------------------------------------- BTstack's helpers */
char* bd_addr_to_str(const bd_addr_t addr) {
    char* p = g_addr_str;
    for (int i = 0; i < 6; i++) {
        *p++ = hexchar(addr[i] >> 4);
        *p++ = hexchar(addr[i] & 0x0f);
        *p++ = ':';
    }
    *--p = 0;
    return g_addr_str;
}

char* uuid128_to_str(const uint8_t* uuid) {
    int j = 0;
    const int dashes = (1 << 3) | (1 << 5) | (1 << 7) | (1 << 9);
    for (int i = 0; i < 16; i++) {
        g_uuid_str[j++] = hexchar(uuid[i] >> 4);
        g_uuid_str[j++] = hexchar(uuid[i] & 0x0f);
        if (dashes & (1 << i)) g_uuid_str[j++] = '-';
    }
    g_uuid_str[j] = 0;
    return g_uuid_str;
}

int uuid_has_bluetooth_prefix(const uint8_t* uuid128) { return memcmp(uuid128 + 4, kBase + 4, 12) == 0; }

uint16_t little_endian_read_16(const uint8_t* b, int p) { return (uint16_t)(b[p] | b[p + 1] << 8); }
uint32_t little_endian_read_32(const uint8_t* b, int p) { return (uint32_t)b[p] | (uint32_t)b[p + 1] << 8 | (uint32_t)b[p + 2] << 16 | (uint32_t)b[p + 3] << 24; }
uint16_t big_endian_read_16(const uint8_t* b, int p) { return (uint16_t)(b[p] << 8 | b[p + 1]); }
uint32_t big_endian_read_32(const uint8_t* b, int p) { return (uint32_t)b[p] << 24 | (uint32_t)b[p + 1] << 16 | (uint32_t)b[p + 2] << 8 | (uint32_t)b[p + 3]; }
void little_endian_store_16(uint8_t* b, uint16_t p, uint16_t v) {
    b[p] = (uint8_t)v;
    b[p + 1] = (uint8_t)(v >> 8);
}
void big_endian_store_16(uint8_t* b, uint16_t p, uint16_t v) {
    b[p] = (uint8_t)(v >> 8);
    b[p + 1] = (uint8_t)v;
}

/* ad_data_contains_uuid128: a 16-, 32- or 128-bit service list (incomplete or complete) naming it */
static bool ad_contains(uint8_t len, const uint8_t* data, const uint8_t* uuid128) {
    for (int i = 0; i + 1 < len;) {
        int l = data[i];
        if (l == 0 || i + 1 + l > len) break;
        uint8_t type = data[i + 1];
        const uint8_t* v = data + i + 2;
        int n = l - 1;
        if ((type == 0x02 || type == 0x03) && uuid_has_bluetooth_prefix(uuid128) && uuid128[0] == 0 && uuid128[1] == 0) {
            for (int k = 0; k + 1 < n; k += 2)
                if (v[k] == uuid128[3] && v[k + 1] == uuid128[2]) return true;
        } else if ((type == 0x04 || type == 0x05) && uuid_has_bluetooth_prefix(uuid128)) {
            for (int k = 0; k + 3 < n; k += 4)
                if (v[k] == uuid128[3] && v[k + 1] == uuid128[2] && v[k + 2] == uuid128[1] && v[k + 3] == uuid128[0]) return true;
        } else if (type == 0x06 || type == 0x07) {
            for (int k = 0; k + 15 < n; k += 16) {
                bool same = true;
                for (int b = 0; b < 16 && same; b++) same = v[k + b] == uuid128[15 - b];
                if (same) return true;
            }
        }
        i += 1 + l;
    }
    return false;
}

int att_server_notify(hci_con_handle_t con_handle, uint16_t attribute_handle, const uint8_t* value, uint16_t value_len) {
    rw::charge(rw::cost(30000.0));
    if (!is_server(con_handle)) return ERROR_CODE_UNKNOWN_CONNECTION_IDENTIFIER;
    if (!take_acl()) return BTSTACK_ACL_BUFFERS_FULL;
    if (value_len > kMtu - 3) value_len = kMtu - 3;   // a notification carries MTU − 3 bytes
    set_value(attribute_handle, value, value_len, true);
    return ERROR_CODE_SUCCESS;
}

int att_server_indicate(hci_con_handle_t con_handle, uint16_t attribute_handle, const uint8_t* value, uint16_t value_len) {
    return att_server_notify(con_handle, attribute_handle, value, value_len);
}

int att_server_can_send_packet_now(hci_con_handle_t con_handle) {
    if (!is_server(con_handle)) return 0;
    uint64_t epoch = rw::now_ns() / kInterval;
    return epoch != g_acl_epoch || g_acl_used < kAclBuffers;
}

/* ---------------------------------------------------------------- UUID / address / advertisement (BTstackLib.cpp) */
UUID::UUID(void) { memset(uuid, 0, 16); }

UUID::UUID(const uint8_t u[16]) { memcpy(this->uuid, u, 16); }

UUID::UUID(const char* uuidStr) {
    memset(uuid, 0, 16);
    int len = (int)strlen(uuidStr);
    if (len <= 4) {
        unsigned int uuid16;
        if (sscanf(uuidStr, "%x", &uuid16) == 1) {
            memcpy(uuid, kBase, 16);
            uuid[2] = (uint8_t)(uuid16 >> 8);
            uuid[3] = (uint8_t)uuid16;
        }
        return;
    }

    int i = 0, data = 0, have_nibble = 0;
    while (*uuidStr && i < 16) {
        const char c = *uuidStr++;
        if (c == '-') continue;
        data = data << 4 | nibble(c);
        if (!have_nibble) {
            have_nibble = 1;
            continue;
        }
        uuid[i++] = (uint8_t)data;
        data = 0;
        have_nibble = 0;
    }
}

const uint8_t* UUID::getUuid(void) const { return uuid; }

const char* UUID::getUuidString() const {
    if (uuid_has_bluetooth_prefix(uuid)) {
        snprintf(g_uuid16_str, sizeof g_uuid16_str, "%04x", (uint16_t)big_endian_read_32(uuid, 0));
        return g_uuid16_str;
    }
    return uuid128_to_str(uuid);
}

const char* UUID::getUuid128String() const { return uuid128_to_str(uuid); }

bool UUID::matches(UUID* other) const { return memcmp(this->uuid, other->uuid, 16) == 0; }

BD_ADDR::BD_ADDR(void) {}

BD_ADDR::BD_ADDR(const char* address_string, BD_ADDR_TYPE type) : address_type(type) {
    if (sscanf(address_string, "%hhx:%hhx:%hhx:%hhx:%hhx:%hhx", address, address + 1, address + 2, address + 3, address + 4, address + 5) != 6)
        memset(address, 0, 6);
}

BD_ADDR::BD_ADDR(const uint8_t a[6], BD_ADDR_TYPE type) : address_type(type) { memcpy(this->address, a, 6); }

const uint8_t* BD_ADDR::getAddress(void) { return address; }

const char* BD_ADDR::getAddressString(void) { return bd_addr_to_str(address); }

BD_ADDR_TYPE BD_ADDR::getAddressType(void) { return address_type; }

static const uint8_t iBeaconAdvertisement01[] = {0x02, 0x01};
static const uint8_t iBeaconAdvertisement38[] = {0x1a, 0xff, 0x4c, 0x00, 0x02, 0x15};

BLEAdvertisement::BLEAdvertisement(uint8_t* event_packet)
    : advertising_event_type(event_packet[2]), rssi(event_packet[10]), data_length(event_packet[11]), iBeacon_UUID(nullptr) {
    bd_addr_t addr;
    for (int i = 0; i < 6; i++) addr[i] = event_packet[4 + 5 - i];
    bd_addr = BD_ADDR(addr, (BD_ADDR_TYPE)event_packet[3]);
    memcpy(data, &event_packet[12], LE_ADVERTISING_DATA_SIZE);
}

BLEAdvertisement::~BLEAdvertisement() { delete iBeacon_UUID; }

const uint8_t* BLEAdvertisement::getAdvData(void) { return data; }

BD_ADDR* BLEAdvertisement::getBdAddr(void) { return &bd_addr; }

BD_ADDR_TYPE BLEAdvertisement::getBdAddrType(void) { return bd_addr.getAddressType(); }

int BLEAdvertisement::getRssi(void) { return rssi > 127 ? rssi - 256 : rssi; }

bool BLEAdvertisement::containsService(UUID* service) { return ad_contains(data_length, data, service->getUuid()); }

bool BLEAdvertisement::nameHasPrefix(const char* name_prefix) {
    int prefix = (int)strlen(name_prefix);
    for (int i = 0; i + 1 < data_length;) {
        int l = data[i];
        if (l == 0 || i + 1 + l > data_length) break;
        uint8_t type = data[i + 1];
        int n = l - 1;
        if (type == 8 || type == 9) {
            int compare = prefix > n ? n : prefix;
            if (strncmp(name_prefix, (const char*)data + i + 2, compare) == 0) return true;
        }
        i += 1 + l;
    }
    return false;
}

bool BLEAdvertisement::isIBeacon(void) {
    return memcmp(iBeaconAdvertisement01, data, sizeof iBeaconAdvertisement01) == 0 && memcmp(iBeaconAdvertisement38, &data[3], sizeof iBeaconAdvertisement38) == 0;
}

const UUID* BLEAdvertisement::getIBeaconUUID(void) {
    if (!iBeacon_UUID) iBeacon_UUID = new UUID(&data[9]);
    return iBeacon_UUID;
}

uint16_t BLEAdvertisement::getIBeaconMajorID(void) { return big_endian_read_16(data, 25); }
uint16_t BLEAdvertisement::getIBecaonMinorID(void) { return big_endian_read_16(data, 27); }
uint8_t BLEAdvertisement::getiBeaconMeasuredPower(void) { return data[29]; }

BLECharacteristic::BLECharacteristic(void) { memset(&characteristic, 0, sizeof characteristic); }

BLECharacteristic::BLECharacteristic(gatt_client_characteristic_t c) : characteristic(c), uuid(c.uuid128) {}

const UUID* BLECharacteristic::getUUID(void) { return &uuid; }

bool BLECharacteristic::matches(UUID* u) { return this->uuid.matches(u); }

bool BLECharacteristic::isValueHandle(uint16_t value_handle) { return characteristic.value_handle == value_handle; }

const gatt_client_characteristic_t* BLECharacteristic::getCharacteristic(void) { return &characteristic; }

gatt_client_notification_t* BLECharacteristic::getNotifier() { return &notify; }

BLEService::BLEService(void) { memset(&service, 0, sizeof service); }

BLEService::BLEService(gatt_client_service_t s) : service(s), uuid(s.uuid128) {}

const UUID* BLEService::getUUID(void) { return &uuid; }

bool BLEService::matches(UUID* u) { return this->uuid.matches(u); }

const gatt_client_service_t* BLEService::getService(void) { return &service; }

BLEDevice::BLEDevice(void) : handle(0) {}

BLEDevice::BLEDevice(hci_con_handle_t h) : handle(h) {}

hci_con_handle_t BLEDevice::getHandle(void) { return handle; }

int BLEDevice::discoverGATTServices(void) { return BTstack.discoverGATTServices(this); }
int BLEDevice::discoverCharacteristicsForService(BLEService* service) { return BTstack.discoverCharacteristicsForService(this, service); }
int BLEDevice::readCharacteristic(BLECharacteristic* c) { return BTstack.readCharacteristic(this, c); }
int BLEDevice::writeCharacteristic(BLECharacteristic* c, uint8_t* data, uint16_t size) { return BTstack.writeCharacteristic(this, c, data, size); }
int BLEDevice::writeCharacteristicWithoutResponse(BLECharacteristic* c, uint8_t* data, uint16_t size) {
    return BTstack.writeCharacteristicWithoutResponse(this, c, data, size);
}
int BLEDevice::subscribeForNotifications(BLECharacteristic* c) { return BTstack.subscribeForNotifications(this, c); }
int BLEDevice::unsubscribeFromNotifications(BLECharacteristic* c) { return BTstack.unsubscribeFromNotifications(this, c); }
int BLEDevice::subscribeForIndications(BLECharacteristic* c) { return BTstack.subscribeForIndications(this, c); }
int BLEDevice::unsubscribeFromIndications(BLECharacteristic* c) { return BTstack.unsubscribeFromIndications(this, c); }

/* ---------------------------------------------------------------- the manager */
BTstackManager::BTstackManager(void) {}

void BTstackManager::setBLEAdvertisementCallback(void (*cb)(BLEAdvertisement*)) { bleAdvertismentCallback = cb; }
void BTstackManager::setBLEDeviceConnectedCallback(void (*cb)(BLEStatus, BLEDevice*)) { bleDeviceConnectedCallback = cb; }
void BTstackManager::setBLEDeviceDisconnectedCallback(void (*cb)(BLEDevice*)) { bleDeviceDisconnectedCallback = cb; }
void BTstackManager::setGATTServiceDiscoveredCallback(void (*cb)(BLEStatus, BLEDevice*, BLEService*)) { gattServiceDiscoveredCallback = cb; }
void BTstackManager::setGATTCharacteristicDiscoveredCallback(void (*cb)(BLEStatus, BLEDevice*, BLECharacteristic*)) { gattCharacteristicDiscoveredCallback = cb; }
void BTstackManager::setGATTCharacteristicNotificationCallback(void (*cb)(BLEDevice*, uint16_t, uint8_t*, uint16_t)) { gattCharacteristicNotificationCallback = cb; }
void BTstackManager::setGATTCharacteristicIndicationCallback(void (*cb)(BLEDevice*, uint16_t, uint8_t*, uint16_t)) { gattCharacteristicIndicationCallback = cb; }
void BTstackManager::setGATTCharacteristicReadCallback(void (*cb)(BLEStatus, BLEDevice*, uint8_t*, uint16_t)) { gattCharacteristicReadCallback = cb; }
void BTstackManager::setGATTDoneCallback(void (*)(BLEStatus, BLEDevice*)) {}   // the library keeps no such callback
void BTstackManager::setGATTCharacteristicWrittenCallback(void (*cb)(BLEStatus, BLEDevice*)) { gattCharacteristicWrittenCallback = cb; }
void BTstackManager::setGATTCharacteristicSubscribedCallback(void (*cb)(BLEStatus, BLEDevice*)) { gattCharacteristicSubscribedCallback = cb; }
void BTstackManager::setGATTCharacteristicUnsubscribedCallback(void (*cb)(BLEStatus, BLEDevice*)) { gattCharacteristicUnsubscribedCallback = cb; }
void BTstackManager::setGATTCharacteristicRead(uint16_t (*cb)(uint16_t, uint8_t*, uint16_t)) { gattReadCallback = cb; }
void BTstackManager::setGATTCharacteristicWrite(int (*cb)(uint16_t, uint8_t*, uint16_t)) { gattWriteCallback = cb; }

int BTstackManager::discoverGATTServices(BLEDevice* device) {
    g_action = gattActionServiceQuery;
    return start(client(device->getHandle()), OP_SERVICES);
}

int BTstackManager::discoverCharacteristicsForService(BLEDevice* device, BLEService* service) {
    g_action = gattActionCharacteristicQuery;
    Client* c = client(device->getHandle());
    int r = start(c, OP_CHARS);
    if (r == ERROR_CODE_SUCCESS) c->svc = *service->getService();
    return r;
}

int BTstackManager::readCharacteristic(BLEDevice* device, BLECharacteristic* characteristic) {
    Client* c = client(device->getHandle());
    int r = start(c, OP_READ);
    if (r == ERROR_CODE_SUCCESS) c->handle = characteristic->getCharacteristic()->value_handle;
    return r;
}

int BTstackManager::writeCharacteristic(BLEDevice* device, BLECharacteristic* characteristic, uint8_t* data, uint16_t size) {
    g_action = gattActionWrite;
    Client* c = client(device->getHandle());
    if (!c) return ERROR_CODE_UNKNOWN_CONNECTION_IDENTIFIER;
    if (c->busy) return GATT_CLIENT_IN_WRONG_STATE;
    if (size > kMtu - 3) return GATT_CLIENT_VALUE_TOO_LONG;
    start(c, OP_WRITE);
    c->handle = characteristic->getCharacteristic()->value_handle;
    c->len = size;
    if (data && size) memcpy(c->data, data, size);
    return ERROR_CODE_SUCCESS;
}

int BTstackManager::writeCharacteristicWithoutResponse(BLEDevice* device, BLECharacteristic* characteristic, uint8_t* data, uint16_t size) {
    rw::charge(rw::cost(1500.0));
    Client* c = client(device->getHandle());
    if (!c) return ERROR_CODE_UNKNOWN_CONNECTION_IDENTIFIER;
    if (size > kMtu - 3) return GATT_CLIENT_VALUE_TOO_LONG;
    if (!take_acl()) return GATT_CLIENT_BUSY;   // att_dispatch_client_can_send_now: no ACL buffer free
    static uint8_t frame[8 + kMtu];
    int32_t conn = c->conn, h = characteristic->getCharacteristic()->value_handle;
    memcpy(frame, &conn, 4);
    memcpy(frame + 4, &h, 4);
    if (data && size) memcpy(frame + 8, data, size);
    rw::radio(RW_RADIO_BLE_WRITE, frame, 8 + size, nullptr, 0);
    return ERROR_CODE_SUCCESS;
}

static int write_cccd(BLEDevice* device, BLECharacteristic* characteristic, uint16_t configuration) {
    Client* c = client(device->getHandle());
    if (!c) return ERROR_CODE_UNKNOWN_CONNECTION_IDENTIFIER;
    if (c->busy) return GATT_CLIENT_IN_WRONG_STATE;
    uint16_t props = characteristic->getCharacteristic()->properties;
    if ((configuration & GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_NOTIFICATION) && !(props & ATT_PROPERTY_NOTIFY))
        return GATT_CLIENT_CHARACTERISTIC_NOTIFICATION_NOT_SUPPORTED;
    if ((configuration & GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_INDICATION) && !(props & ATT_PROPERTY_INDICATE))
        return GATT_CLIENT_CHARACTERISTIC_INDICATION_NOT_SUPPORTED;
    start(c, OP_CCCD);
    c->handle = characteristic->getCharacteristic()->value_handle;
    c->cfg = configuration;
    return ERROR_CODE_SUCCESS;
}

static void listen_for(BLEDevice* device, BLECharacteristic* characteristic, bool on) {
    Client* c = client(device->getHandle());
    if (!c) return;
    uint16_t h = characteristic->getCharacteristic()->value_handle;
    for (int i = 0; i < c->listens; i++) {
        if (c->listen[i].handle != h) continue;
        if (!on) c->listen[i] = c->listen[--c->listens];
        return;
    }
    if (on && c->listens < kMaxListen) c->listen[c->listens++] = {h};
}

int BTstackManager::subscribeForNotifications(BLEDevice* device, BLECharacteristic* characteristic) {
    g_action = gattActionSubscribe;
    listen_for(device, characteristic, true);   // gatt_client_listen_for_characteristic_value_updates, before the CCCD's write
    return write_cccd(device, characteristic, GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_NOTIFICATION);
}

int BTstackManager::subscribeForIndications(BLEDevice* device, BLECharacteristic* characteristic) {
    g_action = gattActionSubscribe;   // the library registers no listener for indications
    return write_cccd(device, characteristic, GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_INDICATION);
}

int BTstackManager::unsubscribeFromNotifications(BLEDevice* device, BLECharacteristic* characteristic) {
    g_action = gattActionUnsubscribe;
    listen_for(device, characteristic, false);
    return write_cccd(device, characteristic, GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_NONE);
}

int BTstackManager::unsubscribeFromIndications(BLEDevice* device, BLECharacteristic* characteristic) {
    g_action = gattActionUnsubscribe;
    return write_cccd(device, characteristic, GATT_CLIENT_CHARACTERISTICS_CONFIGURATION_NONE);
}

void BTstackManager::bleConnect(BLEAdvertisement* advertisement, int timeout_ms) { bleConnect(advertisement->getBdAddr(), timeout_ms); }

void BTstackManager::bleConnect(BD_ADDR* address, int timeout_ms) { bleConnect(address->getAddressType(), address->getAddress(), timeout_ms); }

void BTstackManager::bleConnect(BD_ADDR_TYPE, const char*, int) {}   // the library does nothing with a text address

void BTstackManager::bleConnect(BD_ADDR_TYPE, const uint8_t address[6], int timeout_ms) {
    if (!g_connecting) {   // gap_connect: one connection attempt at a time
        g_connecting = true;
        memcpy(g_conn_addr, address, 6);
    }
    ensure_task();
    if (!timeout_ms) return;
    g_conn_deadline = rw::now_ns() + (uint64_t)timeout_ms * 1000000ull;
}

void BTstackManager::bleDisconnect(BLEDevice* device) {
    g_conn_deadline = 0;
    int32_t conn = device->getHandle();
    if (rw::radio_available()) rw::radio(RW_RADIO_BLE_DISCONNECT, &conn, sizeof conn, nullptr, 0);
}

void BTstackManager::setPublicBdAddr(bd_addr_t) {}   // the CYW43439 keeps its own address

void BTstackManager::setup(void) { setup("BTstack LE Shield"); }

void BTstackManager::setup(const char* name) {
    rw::charge(rw::cost(50000.0));
    rw_hal_set_bt(1, true);   // [radio-current] the controller draws while it is on
    // flags 0x02 (LE General Discoverable) and the complete name, as the library builds them
    size_t n = strlen(name);
    if (n > 26) n = 26;
    g_adv[0] = 0x02;
    g_adv[1] = 0x01;
    g_adv[2] = 0x02;
    g_adv[3] = (uint8_t)(n + 1);
    g_adv[4] = 0x09;
    memcpy(g_adv + 5, name, n);
    g_adv_len = (uint8_t)(5 + n);
    g_setup = true;
    if (!rw::radio_available()) {
        rw::log_once(0xB70, RW_LOG_INFO, "BTstack on a lone board: no other radios exist (place the board in a RobotWin world)");
        return;
    }

    uint8_t mac[6];
    if (rw::radio(RW_RADIO_BLE_INIT, name, (int)strlen(name) + 1, mac, 6) >= 6) memcpy(g_mac, mac, 6);
    ensure_task();
    push_adv();
}

void BTstackManager::enablePacketLogger() {}
void BTstackManager::enableDebugLogger() {}
void BTstackManager::loop(void) {}   // BTstack runs in its own context (Arduino-Pico's async context)

void BTstackManager::setAdvData(uint16_t size, const uint8_t* data) {
    g_adv_len = (uint8_t)(size < 31 ? size : 31);
    memcpy(g_adv, data, g_adv_len);
    push_adv();
}

void BTstackManager::setScanData(uint16_t size, const uint8_t* data) {
    g_sr_len = (uint8_t)(size < 31 ? size : 31);
    memcpy(g_sr, data, g_sr_len);
    push_adv();
}

void BTstackManager::iBeaconConfigure(UUID* uuid, uint16_t major_id, uint16_t minor_id, uint8_t measured_power) {
    memcpy(g_adv, iBeaconAdvertisement01, sizeof iBeaconAdvertisement01);
    g_adv[2] = 0x06;
    memcpy(&g_adv[3], iBeaconAdvertisement38, sizeof iBeaconAdvertisement38);
    memcpy(&g_adv[9], uuid->getUuid(), 16);
    big_endian_store_16(g_adv, 25, major_id);
    big_endian_store_16(g_adv, 27, minor_id);
    g_adv[29] = measured_power;
    g_adv_len = 30;
    push_adv();
}

void BTstackManager::startAdvertising() {
    g_adv_on = true;
    push_adv();
}

void BTstackManager::stopAdvertising() {
    g_adv_on = false;
    push_adv();
}

void BTstackManager::bleStartScanning(void) {
    if (!g_scan_on) {
        g_scan_on = true;
        g_scan_start = g_scan_last = rw::now_ns();
    }
    ensure_task();
}

void BTstackManager::bleStopScanning(void) { g_scan_on = false; }

void BTstackManager::addGATTService(UUID* uuid) {
    memcpy(g_service, uuid->getUuid(), 16);
    g_have_service = true;
}

uint16_t BTstackManager::addGATTCharacteristic(UUID* uuid, uint16_t flags, const char* text) {
    return add_characteristic(uuid, flags, (const uint8_t*)text, (uint16_t)strlen(text));
}

uint16_t BTstackManager::addGATTCharacteristic(UUID* uuid, uint16_t flags, uint8_t* data, uint16_t data_len) {
    return add_characteristic(uuid, flags, data, data_len);
}

uint16_t BTstackManager::addGATTCharacteristicDynamic(UUID* uuid, uint16_t flags, uint16_t) {
    return add_characteristic(uuid, (uint16_t)(flags | ATT_PROPERTY_DYNAMIC), nullptr, 0);
}

BTstackManager BTstack;

#elif defined(ROBOTWIN_STM32)
#include "rw_internal.h"
/* [stm32] a Blue Pill has no radio */
namespace rw {
void hal_ble_reset() {}
}  // namespace rw
#endif
