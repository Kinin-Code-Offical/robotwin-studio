/* [ornek-uyum] WebServer's path patterns (Uri.h, uri/). */
#include <regex>
#include <string>
#include "uri/UriBraces.h"
#include "uri/UriGlob.h"
#include "uri/UriRegex.h"

bool UriBraces::canHandle(const String& requestUri, std::vector<String>& pathArgs) {
    pathArgs.clear();
    const std::string pattern = _uri.c_str(), path = requestUri.c_str();
    size_t p = 0, r = 0;
    while (p < pattern.size()) {
        if (pattern.compare(p, 2, "{}") != 0) {
            if (r >= path.size() || path[r] != pattern[p]) return false;
            p++;
            r++;
            continue;
        }

        p += 2;
        const size_t end = p < pattern.size() ? path.find(pattern[p], r) : path.size();   // up to the character after the braces
        if (end == std::string::npos) return false;
        const std::string value = path.substr(r, end - r);
        if (value.find('/') != std::string::npos) return false;
        pathArgs.push_back(String(value.c_str()));
        r = end;
    }

    return r == path.size();
}

static bool glob(const char* p, const char* s) {
    for (; *p; p++, s++) {
        if (*p == '*') {
            for (p++;; s++) {
                if (glob(p, s)) return true;
                if (!*s) return false;
            }
        }

        if (!*s || (*p != '?' && *p != *s)) return false;
    }

    return !*s;
}

bool UriGlob::canHandle(const String& requestUri, std::vector<String>&) { return glob(_uri.c_str(), requestUri.c_str()); }

bool UriRegex::canHandle(const String& requestUri, std::vector<String>& pathArgs) {
    pathArgs.clear();
    std::cmatch found;
    try {
        if (!std::regex_match(requestUri.c_str(), found, std::regex(_uri.c_str()))) return false;
    } catch (const std::regex_error&) {
        return false;
    }

    for (size_t i = 1; i < found.size(); i++) pathArgs.push_back(String(found[i].str().c_str()));
    return true;
}
