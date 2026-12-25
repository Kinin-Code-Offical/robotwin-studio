/*
 * RoboTwin ESP32 simulation - the core's WiFiMulti: the strongest network in reach among those added. run() keeps a connection that stands, else
 * scans, joins the best known network and, when it refuses, the next one ([ornek-uyum] WiFiMulti.cpp).
 */
#pragma once
#include <functional>
#include <vector>
#include "WiFi.h"

typedef std::function<bool(void)> ConnectionTestCB_t;

class WiFiMulti {
public:
    bool addAP(const char* ssid, const char* passphrase = NULL);
    uint8_t run(uint32_t connectTimeout = 5000, bool scanHidden = false);
    void setStrictMode(bool bStrict = true) { _strict = bStrict; }
    void setAllowOpenAP(bool bAllowOpenAP = false) { _open = bAllowOpenAP; }
    void APlistClean(void) { _known.clear(); }
    void setConnectionTestCallbackFunc(ConnectionTestCB_t cbFunc) { _test = cbFunc; }

private:
    struct Known {
        String ssid, passphrase;
        bool failed;
    };
    int find(const String& ssid) const;
    std::vector<Known> _known;
    bool _strict = true, _open = false, _tested = false;
    ConnectionTestCB_t _test;
};
