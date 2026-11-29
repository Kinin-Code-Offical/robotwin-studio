/* [spp] BluetoothSerial on the world's radio (see BluetoothSerial.h). */
#include "BluetoothSerial.h"
#include "rw_host_api.h"
#include "rw_internal.h"
#include <string.h>
#include <stdio.h>

namespace {

BluetoothSerial* g_ports[4] = {nullptr, nullptr, nullptr, nullptr};
bool g_task = false;

struct SppPollOut {
    int32_t kind;   /* 1 a client opened the link, 2 it closed */
    int32_t conn;
    uint8_t peer[6];
    uint8_t pad[2];
};

void spp_task(void*) {
    for (;;) {
        for (BluetoothSerial* port : g_ports)
            if (port) port->service();
        rw::sleep_until(rw::now_ns() + 2000000ull);
    }
}

void ensure_task() {
    if (g_task || !rw::radio_available()) return;
    g_task = true;
    rw::create_task(spp_task, "btController", 4096, nullptr, 22);
}

void copy_name(char* to, size_t size, const String& s) {
    memset(to, 0, size);
    strncpy(to, s.c_str(), size - 1);
}

}  // namespace

void rw_hal_set_bt(unsigned user, bool on);

BTAddress::BTAddress(const String& text) {
    memset(_a, 0, 6);
    unsigned v[6] = {0};
    if (sscanf(text.c_str(), "%x:%x:%x:%x:%x:%x", &v[0], &v[1], &v[2], &v[3], &v[4], &v[5]) == 6)
        for (int i = 0; i < 6; i++) _a[i] = (uint8_t)v[i];
}

String BTAddress::toString(bool capital) const {
    char s[18];
    snprintf(s, sizeof s, capital ? "%02X:%02X:%02X:%02X:%02X:%02X" : "%02x:%02x:%02x:%02x:%02x:%02x", _a[0], _a[1], _a[2], _a[3], _a[4], _a[5]);
    return String(s);
}

BluetoothSerial::BluetoothSerial() {
    for (auto& p : g_ports)
        if (!p) {
            p = this;
            break;
        }
}

BluetoothSerial::~BluetoothSerial() {
    for (auto& p : g_ports)
        if (p == this) p = nullptr;
}

bool BluetoothSerial::begin(String localName, bool isMaster, bool disableBLE) {
    (void)disableBLE;
    if (!rw::radio_available()) return false;
    struct { int32_t master; char name[32]; } in;
    in.master = isMaster ? 1 : 0;
    copy_name(in.name, sizeof in.name, localName.length() ? localName : String("ESP32"));
    rw::radio(RW_RADIO_SPP_BEGIN, &in, sizeof in, _mac, sizeof _mac);
    rw_hal_set_bt(2, true);   // [radio-current]
    _started = true;
    _master = isMaster;
    ensure_task();
    if (_cb) {
        esp_spp_cb_param_t p;
        memset(&p, 0, sizeof p);
        _cb(ESP_SPP_INIT_EVT, &p);
        if (!isMaster) _cb(ESP_SPP_START_EVT, &p);
    }
    return true;
}

void BluetoothSerial::end() {
    if (!_started) return;
    rw::radio(RW_RADIO_SPP_END, nullptr, 0, nullptr, 0);
    rw_hal_set_bt(2, false);
    _started = false;
    _conn = 0;
    _count = 0;
}

void BluetoothSerial::pull() {
    if (_conn <= 0) return;
    uint8_t tmp[512];
    int room = (int)sizeof _rx - _count;
    if (room <= 0) return;   /* the receive buffer is full: the link's flow control holds the rest */
    int32_t in = _conn;
    int n = rw::radio(RW_RADIO_SPP_READ, &in, sizeof in, tmp, room < (int)sizeof tmp ? room : (int)sizeof tmp);
    if (n < 0) {
        closed();
        return;
    }
    if (n == 0) return;
    if (_onData) {
        _onData(tmp, (size_t)n);   /* a data callback takes what arrives instead of the buffer, as the core's does */
    } else {
        for (int i = 0; i < n; i++) _rx[(_head + _count + i) % sizeof _rx] = tmp[i];
        _count += n;
    }
    if (_cb) {
        esp_spp_cb_param_t p;
        memset(&p, 0, sizeof p);
        p.data_ind.handle = (uint32_t)_conn;
        p.data_ind.len = (uint16_t)n;
        p.data_ind.data = tmp;
        _cb(ESP_SPP_DATA_IND_EVT, &p);
    }
}

void BluetoothSerial::closed() {
    int was = _conn;
    _conn = 0;
    if (was > 0 && _cb) {
        esp_spp_cb_param_t p;
        memset(&p, 0, sizeof p);
        p.close.handle = (uint32_t)was;
        _cb(ESP_SPP_CLOSE_EVT, &p);
    }
}

void BluetoothSerial::service() {
    if (!_started) return;
    SppPollOut ev;
    for (int k = 0; k < 8; k++) {
        memset(&ev, 0, sizeof ev);
        if (rw::radio(RW_RADIO_SPP_POLL, nullptr, 0, &ev, sizeof ev) != 1) break;
        if (ev.kind == 1 && !_master && _conn <= 0) {
            _conn = ev.conn;
            memcpy(_remote, ev.peer, 6);
            if (_cb) {
                esp_spp_cb_param_t p;
                memset(&p, 0, sizeof p);
                p.srv_open.handle = (uint32_t)ev.conn;
                memcpy(p.srv_open.rem_bda, ev.peer, 6);
                _cb(ESP_SPP_SRV_OPEN_EVT, &p);
            }
        } else if (ev.kind == 2 && ev.conn == _conn) {
            pull();   /* what arrived before it closed is still read */
            closed();
        }
    }
    pull();
}

int BluetoothSerial::available() {
    pull();
    return _count;
}

int BluetoothSerial::peek() {
    pull();
    return _count > 0 ? _rx[_head] : -1;
}

int BluetoothSerial::read() {
    pull();
    if (_count == 0) return -1;
    int c = _rx[_head];
    _head = (_head + 1) % (int)sizeof _rx;
    _count--;
    return c;
}

size_t BluetoothSerial::write(uint8_t c) { return write(&c, 1); }

size_t BluetoothSerial::write(const uint8_t* buffer, size_t size) {
    if (_conn <= 0 || size == 0) return 0;
    static uint8_t in[4 + 990];
    size_t sent = 0;
    while (sent < size) {
        size_t chunk = size - sent < 990 ? size - sent : 990;   /* an RFCOMM frame's payload at a 1 KB MTU */
        int32_t conn = _conn;
        memcpy(in, &conn, 4);
        memcpy(in + 4, buffer + sent, chunk);
        if (rw::radio(RW_RADIO_SPP_WRITE, in, (int)(4 + chunk), nullptr, 0) < 0) break;
        sent += chunk;
    }
    return sent;
}

void BluetoothSerial::flush() {}

bool BluetoothSerial::hasClient() {
    service();
    return _conn > 0;
}

bool BluetoothSerial::connected(int timeout) {
    uint64_t until = rw::now_ns() + (uint64_t)(timeout > 0 ? timeout : 0) * 1000000ull;
    for (;;) {
        service();
        if (_conn > 0) return true;
        if (rw::now_ns() >= until) return false;
        rw::sleep_until(rw::now_ns() + 10000000ull);
    }
}

bool BluetoothSerial::isReady(bool checkMaster, int timeout) {
    (void)timeout;
    return _started && (!checkMaster || _master);
}

bool BluetoothSerial::setPin(const char* pin, uint8_t len) {
    struct { int32_t len; char pin[16]; } in;
    memset(&in, 0, sizeof in);
    in.len = len > 16 ? 16 : len;
    if (pin) memcpy(in.pin, pin, (size_t)in.len);
    if (rw::radio_available()) rw::radio(RW_RADIO_SPP_PIN, &in, sizeof in, nullptr, 0);
    return true;
}

/* a master's connection: an inquiry by name (or a page by address), waited for a connection event at a time */
static int spp_connect(bool byName, const String& name, const uint8_t* addr) {
    struct { int32_t byName; char name[32]; uint8_t addr[6]; uint8_t bluedroid; uint8_t pad; } in;
    memset(&in, 0, sizeof in);
    in.byName = byName ? 1 : 0;
    in.bluedroid = 1;   /* BluetoothSerial: Bluedroid's inquiry (20.48 s for a device without EIR) and connect()'s 32 s wait */
    copy_name(in.name, sizeof in.name, name);
    if (addr) memcpy(in.addr, addr, 6);
    for (;;) {
        int r = rw::radio(RW_RADIO_SPP_CONNECT, &in, sizeof in, nullptr, 0);
        if (r != -2) return r;
        rw::sleep_until(rw::now_ns() + 10000000ull);
    }
}

bool BluetoothSerial::connect(String remoteName) {
    if (!_started || !_master) return false;
    _remoteName = remoteName;
    _haveRemote = false;
    int r = spp_connect(true, remoteName, nullptr);
    if (r <= 0) return false;
    _conn = r;
    if (_cb) {
        esp_spp_cb_param_t p;
        memset(&p, 0, sizeof p);
        p.open.handle = (uint32_t)r;
        _cb(ESP_SPP_OPEN_EVT, &p);
    }
    return true;
}

bool BluetoothSerial::connect(uint8_t remoteAddress[], int channel, int sec_mask, int role) {
    (void)channel; (void)sec_mask; (void)role;
    if (!_started || !_master) return false;
    memcpy(_remote, remoteAddress, 6);
    _haveRemote = true;
    _remoteName = String();
    int r = spp_connect(false, String(), remoteAddress);
    if (r <= 0) return false;
    _conn = r;
    if (_cb) {
        esp_spp_cb_param_t p;
        memset(&p, 0, sizeof p);
        p.open.handle = (uint32_t)r;
        memcpy(p.open.rem_bda, remoteAddress, 6);
        _cb(ESP_SPP_OPEN_EVT, &p);
    }
    return true;
}

bool BluetoothSerial::connect() {
    if (_haveRemote) return connect(_remote);
    if (_remoteName.length()) return connect(_remoteName);
    return false;
}

bool BluetoothSerial::disconnect() {
    if (_conn <= 0) return false;
    int32_t conn = _conn;
    rw::radio(RW_RADIO_SPP_DISCONNECT, &conn, sizeof conn, nullptr, 0);
    closed();
    return true;
}
