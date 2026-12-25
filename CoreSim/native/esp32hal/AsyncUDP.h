/* RoboTwin ESP32 simulation - the core's AsyncUDP.h [esz-udp]: datagrams handed to a function as they come, on the world's network. */
#pragma once
#include <functional>
#include <vector>
#include "Arduino.h"
#include "IPAddress.h"
#include "WiFi.h"

#ifndef CONFIG_TCP_MSS
#define CONFIG_TCP_MSS 1436
#endif

typedef enum {
    TCPIP_ADAPTER_IF_STA = 0,
    TCPIP_ADAPTER_IF_AP,
    TCPIP_ADAPTER_IF_ETH,
    TCPIP_ADAPTER_IF_PPP,
    TCPIP_ADAPTER_IF_MAX
} tcpip_adapter_if_t;

class AsyncUDP;
class AsyncUDPPacket;

typedef std::function<void(AsyncUDPPacket& packet)> AuPacketHandlerFunction;
typedef std::function<void(void* arg, AsyncUDPPacket& packet)> AuPacketHandlerFunctionWithArg;

/* A datagram put together piece by piece. */
class AsyncUDPMessage : public Print {
public:
    AsyncUDPMessage(size_t size = CONFIG_TCP_MSS) : _size(size > CONFIG_TCP_MSS ? CONFIG_TCP_MSS : size) { _bytes.reserve(_size); }
    size_t write(const uint8_t* data, size_t len) override;
    size_t write(uint8_t data) override { return write(&data, 1); }
    using Print::write;
    size_t space() { return _size - _bytes.size(); }
    uint8_t* data() { return _bytes.data(); }
    size_t length() { return _bytes.size(); }
    void flush() override { _bytes.clear(); }
    operator bool() { return _size > 0; }

private:
    std::vector<uint8_t> _bytes;
    size_t _size;
};

/* A datagram that came; writing to it answers its sender. */
class AsyncUDPPacket : public Stream {
public:
    AsyncUDPPacket(AsyncUDP* udp, const uint8_t* data, size_t len, IPAddress local, uint16_t localPort, IPAddress remote, uint16_t remotePort)
        : _udp(udp), _bytes(data, data + len), _local(local), _remote(remote), _localPort(localPort), _remotePort(remotePort) {}

    uint8_t* data() { return _bytes.data(); }
    size_t length() { return _bytes.size(); }
    bool isBroadcast();
    bool isMulticast() { return (_local[0] & 0xF0) == 0xE0; }
    bool isIPv6() { return false; }
    tcpip_adapter_if_t interface();
    IPAddress localIP() { return _local; }
    uint16_t localPort() { return _localPort; }
    IPAddress remoteIP() { return _remote; }
    uint16_t remotePort() { return _remotePort; }
    void remoteMac(uint8_t* mac);

    size_t send(AsyncUDPMessage& message);
    int available() override { return (int)(_bytes.size() - _index); }
    size_t read(uint8_t* data, size_t len);
    int read() override { return _index < _bytes.size() ? _bytes[_index++] : -1; }
    int peek() override { return _index < _bytes.size() ? _bytes[_index] : -1; }
    void flush() override {}
    size_t write(const uint8_t* data, size_t len) override;
    size_t write(uint8_t data) override { return write(&data, 1); }
    using Print::write;

private:
    AsyncUDP* _udp;
    std::vector<uint8_t> _bytes;
    size_t _index = 0;
    IPAddress _local, _remote;
    uint16_t _localPort, _remotePort;
};

class AsyncUDP : public Print {
public:
    AsyncUDP() {}
    AsyncUDP(const AsyncUDP&) = delete;
    AsyncUDP& operator=(const AsyncUDP&) = delete;
    virtual ~AsyncUDP() { close(); }

    void onPacket(AuPacketHandlerFunctionWithArg cb, void* arg = NULL) {
        onPacket([cb, arg](AsyncUDPPacket& packet) { cb(arg, packet); });
    }
    void onPacket(AuPacketHandlerFunction cb) { _handler = cb; }

    bool listen(const IPAddress addr, uint16_t port);
    bool listen(uint16_t port) { return listen(IPAddress(), port); }
    bool listenMulticast(const IPAddress addr, uint16_t port, uint8_t ttl = 1, tcpip_adapter_if_t tcpip_if = TCPIP_ADAPTER_IF_MAX);
    bool connect(const IPAddress addr, uint16_t port);
    void close();

    size_t writeTo(const uint8_t* data, size_t len, const IPAddress addr, uint16_t port, tcpip_adapter_if_t tcpip_if = TCPIP_ADAPTER_IF_MAX);
    size_t write(const uint8_t* data, size_t len) override { return writeTo(data, len, _remote, _remotePort); }
    size_t write(uint8_t data) override { return write(&data, 1); }
    using Print::write;

    size_t broadcastTo(uint8_t* data, size_t len, uint16_t port, tcpip_adapter_if_t tcpip_if = TCPIP_ADAPTER_IF_MAX) { return writeTo(data, len, IPAddress(255, 255, 255, 255), port, tcpip_if); }
    size_t broadcastTo(const char* data, uint16_t port, tcpip_adapter_if_t tcpip_if = TCPIP_ADAPTER_IF_MAX) { return broadcastTo((uint8_t*)data, strlen(data), port, tcpip_if); }
    size_t broadcast(uint8_t* data, size_t len) { return _port ? broadcastTo(data, len, _port) : 0; }
    size_t broadcast(const char* data) { return broadcast((uint8_t*)data, strlen(data)); }
    size_t sendTo(AsyncUDPMessage& message, const IPAddress addr, uint16_t port, tcpip_adapter_if_t tcpip_if = TCPIP_ADAPTER_IF_MAX) { return writeTo(message.data(), message.length(), addr, port, tcpip_if); }
    size_t send(AsyncUDPMessage& message) { return write(message.data(), message.length()); }
    size_t broadcastTo(AsyncUDPMessage& message, uint16_t port, tcpip_adapter_if_t tcpip_if = TCPIP_ADAPTER_IF_MAX) { return broadcastTo(message.data(), message.length(), port, tcpip_if); }
    size_t broadcast(AsyncUDPMessage& message) { return broadcast(message.data(), message.length()); }

    size_t dropCount() { return 0; }
    IPAddress listenIP() { return _addr; }
    bool connected() { return _port != 0; }
    esp_err_t lastErr() { return _error; }
    operator bool() { return _port != 0; }

    void rwPoll();   /* the task that hands the datagrams over */

private:
    bool open(uint16_t port);
    uint16_t _port = 0, _remotePort = 0;
    IPAddress _addr, _remote;
    esp_err_t _error = ESP_OK;
    AuPacketHandlerFunction _handler;
};
