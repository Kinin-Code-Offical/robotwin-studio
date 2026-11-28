/*
 * [netsrv-tls] WiFiClientSecure / NetworkClientSecure for the fast mode. There is no TLS stack here: a connection to a
 * world server's TLS port (8883, 443) reaches the same service in plain, so a sketch that talks MQTTS or HTTPS to the
 * world's server runs as it would; the certificate settings are kept and not checked. In the hardware-compatible mode
 * the core's own client runs mbedTLS against the server's real TLS.
 */
#pragma once
#include "WiFi.h"

class WiFiClientSecure : public WiFiClient {
public:
    WiFiClientSecure() { _secure = true; }
    void setInsecure() {}
    void setCACert(const char*) {}
    void setCertificate(const char*) {}
    void setPrivateKey(const char*) {}
    void setPreSharedKey(const char*, const char*) {}
    void setHandshakeTimeout(unsigned long) {}
    void setTimeout(uint32_t) {}
    bool verify(const char*, const char*) { return true; }
    void setAlpnProtocols(const char**) {}
    int lastError(char* buf, const size_t size) {
        if (buf && size) buf[0] = 0;
        return 0;
    }
};

typedef WiFiClientSecure NetworkClientSecure;
