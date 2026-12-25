/* [netsrv] The fast mode's HTTPClient (HTTPClient.h): HTTP/1.1 over WiFiClient, as the core's. */
#include "HTTPClient.h"
#include <string.h>

static String base64(const String& s) {
    static const char* t = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    String out;
    const unsigned char* p = (const unsigned char*)s.c_str();
    size_t n = s.length();
    for (size_t i = 0; i < n; i += 3) {
        unsigned v = p[i] << 16 | (i + 1 < n ? p[i + 1] << 8 : 0) | (i + 2 < n ? p[i + 2] : 0);
        out += t[(v >> 18) & 63];
        out += t[(v >> 12) & 63];
        out += i + 1 < n ? t[(v >> 6) & 63] : '=';
        out += i + 2 < n ? t[v & 63] : '=';
    }
    return out;
}

bool HTTPClient::begin(String url) { return begin(_own, url); }

bool HTTPClient::begin(WiFiClient& client, String url) {
    end();
    _client = &client;
    int scheme = url.indexOf("://");
    String rest = url;
    bool https = false;
    if (scheme >= 0) {
        String proto = url.substring(0, scheme);
        https = proto.equalsIgnoreCase("https");
        if (!https && !proto.equalsIgnoreCase("http")) return false;
        rest = url.substring(scheme + 3);
    }
    if (https && _client == &_own) _client = &_ownSecure;   /* [netsrv-tls] a secure client of its own */
    int slash = rest.indexOf('/');
    String hostPort = slash >= 0 ? rest.substring(0, slash) : rest;
    _uri = slash >= 0 ? rest.substring(slash) : String("/");
    int at = hostPort.indexOf('@');
    if (at >= 0) {
        _auth = base64(hostPort.substring(0, at));
        hostPort = hostPort.substring(at + 1);
    }
    int colon = hostPort.indexOf(':');
    _port = https ? 443 : 80;
    if (colon >= 0) {
        _port = (uint16_t)hostPort.substring(colon + 1).toInt();
        hostPort = hostPort.substring(0, colon);
    }
    _host = hostPort;
    return _host.length() > 0;
}

bool HTTPClient::begin(String host, uint16_t port, String uri) { return begin(_own, host, port, uri); }

bool HTTPClient::begin(WiFiClient& client, String host, uint16_t port, String uri) {
    end();
    _client = &client;
    _host = host;
    _port = port;
    _uri = uri;
    return _host.length() > 0;
}

void HTTPClient::end() {
    if (_client && (!_reuse || !_canReuse)) _client->stop();
    _headers = String();
    _body = String();
    _bodyRead = false;
    _canReuse = false;
    _code = 0;
    _size = -1;
}

bool HTTPClient::connected() { return _client && _client->connected(); }

void HTTPClient::setAuthorization(const char* user, const char* password) {
    if (user && password) _auth = base64(String(user) + ":" + String(password));
}

void HTTPClient::addHeader(const String& name, const String& value, bool first, bool replace) {
    if (name.equalsIgnoreCase("Connection") || name.equalsIgnoreCase("User-Agent") || name.equalsIgnoreCase("Host")) {
        if (name.equalsIgnoreCase("User-Agent")) _userAgent = value;
        return;
    }
    String line = name + ": " + value + "\r\n";
    if (replace) {
        int i = _headers.indexOf(name + ":");
        if (i >= 0) {
            int e = _headers.indexOf("\r\n", i);
            _headers = _headers.substring(0, i) + _headers.substring(e + 2);
        }
    }
    _headers = first ? line + _headers : _headers + line;
}

void HTTPClient::collectHeaders(const char* headerKeys[], const size_t headerKeysCount) {
    _collected.clear();
    for (size_t i = 0; i < headerKeysCount; i++) _collected.push_back(Pair{String(headerKeys[i]), String()});
}

String HTTPClient::header(const char* name) {
    for (auto& p : _collected)
        if (p.name.equalsIgnoreCase(name)) return p.value;
    return String();
}

String HTTPClient::header(size_t i) { return i < _collected.size() ? _collected[i].value : String(); }

String HTTPClient::headerName(size_t i) { return i < _collected.size() ? _collected[i].name : String(); }

bool HTTPClient::hasHeader(const char* name) {
    for (auto& p : _collected)
        if (p.name.equalsIgnoreCase(name) && p.value.length() > 0) return true;
    return false;
}

bool HTTPClient::connect() {
    if (!_client) return false;
    if (_client->connected() && _reuse) return true;
    _client->stop();
    return _client->connect(_host.c_str(), _port) == 1;
}

int HTTPClient::GET() { return sendRequest("GET"); }

int HTTPClient::sendRequest(const char* type, String payload) {
    return sendRequest(type, (uint8_t*)payload.c_str(), payload.length());
}

int HTTPClient::sendRequest(const char* type, uint8_t* payload, size_t size) {
    _body = String();
    _bodyRead = false;
    _size = -1;
    _code = 0;
    if (_collectAll) _collected.clear();
    for (auto& p : _collected) p.value = String();
    if (!connect()) return HTTPC_ERROR_CONNECTION_REFUSED;
    String head = String(type) + " " + _uri + (_http10 ? " HTTP/1.0\r\n" : " HTTP/1.1\r\n");
    head += "Host: " + _host + (_port != 80 ? ":" + String(_port) : String()) + "\r\n";
    head += "User-Agent: " + _userAgent + "\r\n";
    head += String("Connection: ") + (_reuse && !_http10 ? "keep-alive" : "close") + "\r\n";
    head += "Accept-Encoding: identity;q=1,chunked;q=0.1,*;q=0\r\n";
    if (_auth.length() > 0) head += "Authorization: Basic " + _auth + "\r\n";
    if (payload && size > 0) head += "Content-Length: " + String((unsigned)size) + "\r\n";
    else if (strcmp(type, "POST") == 0 || strcmp(type, "PUT") == 0 || strcmp(type, "PATCH") == 0) head += "Content-Length: 0\r\n";
    head += _headers + "\r\n";
    if (_client->write((const uint8_t*)head.c_str(), head.length()) != head.length()) return HTTPC_ERROR_SEND_HEADER_FAILED;
    if (payload && size > 0 && _client->write(payload, size) != size) return HTTPC_ERROR_SEND_PAYLOAD_FAILED;
    return handleHeaderResponse();
}

bool HTTPClient::readLine(String& line) {
    line = String();
    unsigned long start = millis();
    while (millis() - start < _timeout) {
        if (_client->available() > 0) {
            int c = _client->read();
            if (c < 0) continue;
            if (c == '\n') {
                if (line.endsWith("\r")) line.remove(line.length() - 1);
                return true;
            }
            line += (char)c;
            start = millis();
        } else if (!_client->connected()) {
            return line.length() > 0;
        } else {
            delay(1);
        }
    }
    return false;
}

int HTTPClient::handleHeaderResponse() {
    String line;
    _encoding = HTTPC_TE_IDENTITY;
    bool keepAlive = !_http10;
    while (true) {
        if (!readLine(line)) return _client->connected() ? HTTPC_ERROR_READ_TIMEOUT : HTTPC_ERROR_CONNECTION_LOST;
        if (_code == 0) {
            if (!line.startsWith("HTTP/1.")) return HTTPC_ERROR_NO_HTTP_SERVER;
            int sp = line.indexOf(' ');
            _code = line.substring(sp + 1).toInt();
            continue;
        }
        if (line.length() == 0) break;
        int colon = line.indexOf(':');
        if (colon <= 0) continue;
        String name = line.substring(0, colon);
        String value = line.substring(colon + 1);
        value.trim();
        if (name.equalsIgnoreCase("Content-Length")) _size = value.toInt();
        if (name.equalsIgnoreCase("Transfer-Encoding") && value.equalsIgnoreCase("chunked")) _encoding = HTTPC_TE_CHUNKED;
        if (name.equalsIgnoreCase("Connection") && value.equalsIgnoreCase("close")) keepAlive = false;
        if (_collectAll) _collected.push_back(Pair{name, value});
        else
            for (auto& p : _collected)
                if (p.name.equalsIgnoreCase(name)) p.value = value;
    }
    _canReuse = keepAlive;
    if (_code == 100) {
        _code = 0;
        return handleHeaderResponse();
    }
    return _code;
}

String HTTPClient::getString() {
    if (_bodyRead) return _body;
    _bodyRead = true;
    if (!_client) return _body;
    unsigned long start = millis();
    auto readBytes = [&](int want) {
        while ((want < 0 || want > 0) && millis() - start < _timeout) {
            if (_client->available() > 0) {
                int c = _client->read();
                if (c < 0) continue;
                _body += (char)c;
                if (want > 0) want--;
                start = millis();
            } else if (!_client->connected()) {
                break;
            } else {
                delay(1);
            }
        }
    };
    if (_encoding == HTTPC_TE_CHUNKED) {
        String line;
        while (readLine(line)) {
            int n = (int)strtol(line.c_str(), nullptr, 16);
            if (n <= 0) {
                readLine(line);
                break;
            }
            readBytes(n);
            readLine(line);   // the CRLF after the chunk
        }
    } else if (_size >= 0) {
        readBytes(_size);
    } else {
        readBytes(-1);   // until the server closes
        _canReuse = false;
    }
    return _body;
}

int HTTPClient::writeToStream(Stream* stream) {
    if (!stream) return HTTPC_ERROR_NO_STREAM;
    String s = getString();
    return (int)stream->write((const uint8_t*)s.c_str(), s.length());
}

String HTTPClient::errorToString(int error) {
    switch (error) {
        case HTTPC_ERROR_CONNECTION_REFUSED: return "connection refused";
        case HTTPC_ERROR_SEND_HEADER_FAILED: return "send header failed";
        case HTTPC_ERROR_SEND_PAYLOAD_FAILED: return "send payload failed";
        case HTTPC_ERROR_NOT_CONNECTED: return "not connected";
        case HTTPC_ERROR_CONNECTION_LOST: return "connection lost";
        case HTTPC_ERROR_NO_STREAM: return "no stream";
        case HTTPC_ERROR_NO_HTTP_SERVER: return "no HTTP server";
        case HTTPC_ERROR_TOO_LESS_RAM: return "too less ram";
        case HTTPC_ERROR_ENCODING: return "Transfer-Encoding not supported";
        case HTTPC_ERROR_STREAM_WRITE: return "Stream write error";
        case HTTPC_ERROR_READ_TIMEOUT: return "read Timeout";
        default: return String();
    }
}
