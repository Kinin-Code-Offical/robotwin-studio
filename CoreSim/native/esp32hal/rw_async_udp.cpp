/* [esz-udp] AsyncUDP on the world's radio: the core hands datagrams over from a task of its own ("async_udp"); here that task looks at the
   open sockets' queues every millisecond. */
#include <algorithm>
#include "AsyncUDP.h"
#include "rw_internal.h"

namespace {
std::vector<AsyncUDP*> g_open;
bool g_task = false;
uint16_t g_next_port = 49152;

void udp_task(void*) {
    for (;;) {
        const std::vector<AsyncUDP*> now = g_open;   // a handler may open or close sockets
        for (AsyncUDP* u : now)
            if (std::find(g_open.begin(), g_open.end(), u) != g_open.end()) u->rwPoll();
        vTaskDelay(1);
    }
}

IPAddress broadcast_of(IPAddress ip, IPAddress mask) { return IPAddress((uint32_t)ip | ~(uint32_t)mask); }
}  // namespace

size_t AsyncUDPMessage::write(const uint8_t* data, size_t len) {
    const size_t n = std::min(len, space());
    _bytes.insert(_bytes.end(), data, data + n);
    return n;
}

bool AsyncUDPPacket::isBroadcast() {
    if ((uint32_t)_local == 0xFFFFFFFFu) return true;
    return interface() == TCPIP_ADAPTER_IF_AP ? _local == broadcast_of(WiFi.softAPIP(), IPAddress(255, 255, 255, 0))
                                              : _local == broadcast_of(WiFi.localIP(), WiFi.subnetMask());
}

tcpip_adapter_if_t AsyncUDPPacket::interface() {
    const IPAddress ap = WiFi.softAPIP();
    return (WiFi.getMode() & WIFI_MODE_AP) && _remote[0] == ap[0] && _remote[1] == ap[1] && _remote[2] == ap[2] ? TCPIP_ADAPTER_IF_AP : TCPIP_ADAPTER_IF_STA;
}

void AsyncUDPPacket::remoteMac(uint8_t* mac) { memset(mac, 0, 6); }

size_t AsyncUDPPacket::send(AsyncUDPMessage& message) { return write(message.data(), message.length()); }

size_t AsyncUDPPacket::read(uint8_t* data, size_t len) {
    const size_t n = std::min(len, _bytes.size() - _index);
    memcpy(data, _bytes.data() + _index, n);
    _index += n;
    return n;
}

size_t AsyncUDPPacket::write(const uint8_t* data, size_t len) { return _udp ? _udp->writeTo(data, len, _remote, _remotePort) : 0; }

bool AsyncUDP::open(uint16_t port) {
    close();
    _port = port ? port : g_next_port++;
    if (g_next_port == 0) g_next_port = 49152;
    uint16_t in[2] = {_port, 1};
    rw::radio(RW_RADIO_UDP_BIND, in, sizeof in, nullptr, 0);
    g_open.push_back(this);
    if (!g_task) {
        g_task = true;
        xTaskCreatePinnedToCore(udp_task, "async_udp", 4096, nullptr, 3, nullptr, 0);
    }

    _error = ESP_OK;
    return true;
}

void AsyncUDP::close() {
    if (!_port) return;
    uint16_t in[2] = {_port, 0};
    rw::radio(RW_RADIO_UDP_BIND, in, sizeof in, nullptr, 0);
    _port = _remotePort = 0;
    g_open.erase(std::remove(g_open.begin(), g_open.end(), this), g_open.end());
}

bool AsyncUDP::listen(const IPAddress addr, uint16_t port) {
    _addr = addr;
    return open(port);
}

bool AsyncUDP::listenMulticast(const IPAddress addr, uint16_t port, uint8_t, tcpip_adapter_if_t) {
    if ((addr[0] & 0xF0) != 0xE0) return false;
    _addr = addr;
    return open(port);
}

bool AsyncUDP::connect(const IPAddress addr, uint16_t port) {
    if (!open(0)) return false;
    _remote = addr;
    _remotePort = port;
    return true;
}

size_t AsyncUDP::writeTo(const uint8_t* data, size_t len, const IPAddress addr, uint16_t port, tcpip_adapter_if_t) {
    if (!_port && !open(0)) return 0;
    if (!data || len == 0 || !port) return 0;
    if (len > CONFIG_TCP_MSS) len = CONFIG_TCP_MSS;
    std::vector<uint8_t> frame(8 + len);
    const uint32_t ip = (uint32_t)addr;
    memcpy(frame.data(), &ip, 4);
    memcpy(frame.data() + 4, &port, 2);
    memcpy(frame.data() + 6, &_port, 2);
    memcpy(frame.data() + 8, data, len);
    const int rc = rw::radio(RW_RADIO_UDP_SEND, frame.data(), (int)frame.size(), nullptr, 0);
    rw::charge(rw::cost(30000.0 + len * 40.0));
    _error = rc >= 0 ? ESP_OK : ESP_FAIL;
    return rc >= 0 ? len : 0;
}

void AsyncUDP::rwPoll() {
    uint8_t buf[12 + 1472];
    const uint16_t in[2] = {_port, 1};
    for (;;) {
        if (in[0] != _port) return;   // the handler closed it
        const int rc = rw::radio(RW_RADIO_UDP_RECV, in, sizeof in, buf, sizeof buf);
        if (rc < 12) return;
        uint32_t from, to;
        uint16_t sport, len;
        memcpy(&from, buf, 4);
        memcpy(&sport, buf + 4, 2);
        memcpy(&len, buf + 6, 2);
        memcpy(&to, buf + 8, 4);
        const IPAddress local(to);
        if (_remotePort && (from != (uint32_t)_remote || sport != _remotePort)) continue;       // a connected socket hears its peer only
        if ((uint32_t)_addr && local != _addr && (_addr[0] & 0xF0) == 0xE0) continue;           // ... a group's, its group only
        if (!_handler) continue;
        rw::charge(rw::cost(20000.0));
        AsyncUDPPacket packet(this, buf + 12, len, local, _port, IPAddress(from), sport);
        AuPacketHandlerFunction handler = _handler;
        handler(packet);
    }
}
