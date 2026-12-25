/* [ornek-uyum] WiFiMulti (WiFiMulti.h) on the world's radio: the scan, the signal of each network and who lets the board in are the medium's. */
#include "WiFiMulti.h"
#include <algorithm>

int WiFiMulti::find(const String& ssid) const {
    for (size_t i = 0; i < _known.size(); i++) {
        if (_known[i].ssid == ssid) return (int)i;
    }

    return -1;
}

bool WiFiMulti::addAP(const char* ssid, const char* passphrase) {
    if (!ssid || !*ssid || strlen(ssid) > 32) {
        log_e("[WIFI][APlistAdd] no ssid or ssid too long");
        return false;
    }

    if (passphrase && strlen(passphrase) > 63) {
        log_e("[WIFI][APlistAdd] passphrase too long");
        return false;
    }

    _known.push_back(Known{String(ssid), String(passphrase ? passphrase : ""), false});
    return true;
}

uint8_t WiFiMulti::run(uint32_t connectTimeout, bool scanHidden) {
    if (WiFi.status() == WL_CONNECTED) {
        const bool good = !_tested && _test ? (_tested = _test()) : !_strict || find(WiFi.SSID()) >= 0;
        if (good) return WL_CONNECTED;
        WiFi.disconnect(false, false);
        delay(10);
    }

    const int16_t seen = WiFi.scanNetworks(false, scanHidden);
    if (seen < 0) return WiFi.status();
    struct Found {
        int known;
        int32_t rssi, channel;
        uint8_t bssid[6];
    };
    std::vector<Found> found;
    for (int i = 0; i < seen; i++) {
        String ssid;
        uint8_t security;
        int32_t rssi, channel;
        uint8_t* bssid;
        if (!WiFi.getNetworkInfo((uint8_t)i, ssid, security, rssi, bssid, channel)) continue;
        if (_open && security == WIFI_AUTH_OPEN && find(ssid) < 0) addAP(ssid.c_str());
        const int k = find(ssid);
        if (k < 0) continue;
        Found f{k, rssi, channel, {0}};
        memcpy(f.bssid, bssid, 6);
        found.push_back(f);
    }

    const bool home = found.empty() && !_known.empty() && WiFi.rwHomeNetwork();
    WiFi.scanDelete();
    if (home) {
        // no router in the world: its virtual home network lets in any name, as WiFi.begin() finds
        WiFi.begin(_known[0].ssid.c_str(), _known[0].passphrase.length() ? _known[0].passphrase.c_str() : nullptr);
        return WiFi.waitForConnectResult(connectTimeout);
    }

    if (found.empty()) {
        log_e("[WIFI] no matching wifi found!");
        return WL_NO_SSID_AVAIL;
    }

    std::sort(found.begin(), found.end(), [this](const Found& a, const Found& b) {
        const bool fa = _known[a.known].failed, fb = _known[b.known].failed;
        return fa != fb ? fb : a.rssi > b.rssi;
    });
    uint8_t status = WL_DISCONNECTED;
    for (const Found& f : found) {
        Known& k = _known[f.known];
        WiFi.disconnect();
        delay(10);
        WiFi.begin(k.ssid.c_str(), k.passphrase.length() ? k.passphrase.c_str() : nullptr, f.channel, f.bssid);
        status = WiFi.waitForConnectResult(connectTimeout);
        if (status == WL_CONNECTED && (!_test || (_tested = _test()))) {
            k.failed = false;
            return status;
        }

        k.failed = true;
    }

    if (std::all_of(_known.begin(), _known.end(), [](const Known& k) { return k.failed; })) {
        for (Known& k : _known) k.failed = false;
    }

    return status == WL_CONNECTED ? (uint8_t)WL_CONNECT_FAILED : status;
}
