/* RoboTwin ESP32 simulation - WebServer's paths by regular expression: its groups are the path's arguments (rw_uri.cpp). */
#pragma once
#include "Uri.h"

class UriRegex : public Uri {
public:
    explicit UriRegex(const char* uri) : Uri(uri) {}
    explicit UriRegex(const String& uri) : Uri(uri) {}
    Uri* clone() const override { return new UriRegex(_uri); }
    bool canHandle(const String& requestUri, std::vector<String>& pathArgs) override;
};
