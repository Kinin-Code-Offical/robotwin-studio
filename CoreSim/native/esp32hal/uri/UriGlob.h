/* RoboTwin ESP32 simulation - WebServer's "/files/*.txt": '*' takes any text, '?' any one character (rw_uri.cpp). */
#pragma once
#include "Uri.h"

class UriGlob : public Uri {
public:
    explicit UriGlob(const char* uri) : Uri(uri) {}
    explicit UriGlob(const String& uri) : Uri(uri) {}
    Uri* clone() const override { return new UriGlob(_uri); }
    bool canHandle(const String& requestUri, std::vector<String>& pathArgs) override;
};
