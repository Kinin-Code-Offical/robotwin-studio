/* RoboTwin ESP32 simulation - WebServer's paths: a Uri is the path itself; UriBraces, UriGlob and UriRegex (uri/) hold a pattern and give what stood in it. */
#pragma once
#include <vector>
#include "WString.h"

class Uri {
public:
    Uri(const char* uri) : _uri(uri) {}
    Uri(const String& uri) : _uri(uri) {}
    Uri(const __FlashStringHelper* uri) : _uri(uri) {}
    virtual ~Uri() {}
    virtual Uri* clone() const { return new Uri(_uri); }
    virtual void initPathArgs(std::vector<String>& pathArgs) { (void)pathArgs; }
    virtual bool canHandle(const String& requestUri, std::vector<String>& pathArgs) {
        (void)pathArgs;
        return _uri == requestUri;
    }

protected:
    const String _uri;
};
