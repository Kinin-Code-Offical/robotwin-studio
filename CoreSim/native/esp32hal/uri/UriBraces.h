/* RoboTwin ESP32 simulation - WebServer's "/users/{}/devices/{}": each pair of braces takes what stands there up to the next '/' (rw_uri.cpp). */
#pragma once
#include "Uri.h"

class UriBraces : public Uri {
public:
    explicit UriBraces(const char* uri) : Uri(uri) {}
    explicit UriBraces(const String& uri) : Uri(uri) {}
    Uri* clone() const override { return new UriBraces(_uri); }
    bool canHandle(const String& requestUri, std::vector<String>& pathArgs) override;
};
