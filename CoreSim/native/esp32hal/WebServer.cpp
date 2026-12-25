/*
 * RoboTwin ESP32 simulation - WebServer (see WebServer.h): one HTTP/1.1 request at a time over the world's TCP. The
 * request is read until its blank line (and its Content-Length of body) within HTTP_MAX_DATA_WAIT of simulated time;
 * GET arguments come from the query, POST / PUT ones also from an application/x-www-form-urlencoded body (the raw body
 * as the argument "plain", as the core gives it); the first route whose path and method match runs, else onNotFound
 * (else a 404). A response not sent by the handler is a 500, as the core's.
 */
#include "WebServer.h"
#include <string>
#include "SHA1Builder.h"
#include "base64.h"
#include "rw_internal.h"

namespace {

HTTPMethod method_of(const String& m) {
    if (m == "GET") return HTTP_GET;
    if (m == "POST") return HTTP_POST;
    if (m == "PUT") return HTTP_PUT;
    if (m == "DELETE") return HTTP_DELETE;
    if (m == "PATCH") return HTTP_PATCH;
    if (m == "HEAD") return HTTP_HEAD;
    if (m == "OPTIONS") return HTTP_OPTIONS;
    return HTTP_ANY;
}

}  // namespace

WebServer::WebServer(int port) : _server((uint16_t)port) {}
WebServer::WebServer(IPAddress addr, int port) : _server((uint16_t)port) { (void)addr; }
WebServer::~WebServer() { close(); }

void WebServer::begin() { _server.begin(); }
void WebServer::begin(uint16_t port) { _server.begin(port); }

void WebServer::close() {
    _server.end();
    if (_client) _client.stop();
}

RequestHandler& WebServer::on(const Uri& uri, HTTPMethod method, THandlerFunction fn, THandlerFunction ufn) {
    std::unique_ptr<Route> r(new Route());
    r->uri.reset(uri.clone());
    r->method = method;
    r->fn = fn;
    r->ufn = ufn;
    _routes.push_back(std::move(r));
    return *_routes.back();
}

/* [wifimgr] The files of a multipart/form-data body to the upload handler, in pieces of HTTP_UPLOAD_BUFLEN: start, the
 * pieces, end, as the core's parser hands them over; the other fields become arguments. */
void WebServer::handleUploads(const THandlerFunction& ufn) {
    int b = _contentType.indexOf("boundary=");
    if (b < 0) return;
    String bnd = _contentType.substring((unsigned int)b + 9);
    if (bnd.startsWith("\"")) bnd = bnd.substring(1, bnd.length() - 1);
    std::string delim = std::string("--") + bnd.c_str();
    size_t at = _raw.find(delim);
    while (at != std::string::npos) {
        size_t headStart = at + delim.size();
        if (_raw.compare(headStart, 2, "--") == 0) break;   // the closing delimiter
        headStart += 2;                                       // CRLF
        size_t headEnd = _raw.find("\r\n\r\n", headStart);
        if (headEnd == std::string::npos) break;
        std::string head = _raw.substr(headStart, headEnd - headStart);
        size_t dataStart = headEnd + 4;
        size_t next = _raw.find("\r\n" + delim, dataStart);
        if (next == std::string::npos) break;
        auto field = [&](const char* key) -> String {
            size_t k = head.find(key);
            if (k == std::string::npos) return String("");
            k += strlen(key);
            size_t e = head.find('"', k);
            return String(head.substr(k, e == std::string::npos ? std::string::npos : e - k).c_str());
        };
        String name = field("name=\""), filename = field("filename=\"");
        size_t ct = head.find("Content-Type:");
        String type = ct == std::string::npos ? String("") : String(head.substr(ct + 13, head.find("\r\n", ct) == std::string::npos ? std::string::npos : head.find("\r\n", ct) - ct - 13).c_str());
        type.trim();
        if (head.find("filename=") != std::string::npos) {
            _upload.status = UPLOAD_FILE_START;
            _upload.name = name;
            _upload.filename = filename;
            _upload.type = type;
            _upload.totalSize = 0;
            _upload.currentSize = 0;
            if (ufn) ufn();
            for (size_t p = dataStart; p < next; p += HTTP_UPLOAD_BUFLEN) {
                size_t n = next - p < HTTP_UPLOAD_BUFLEN ? next - p : HTTP_UPLOAD_BUFLEN;
                memcpy(_upload.buf, _raw.data() + p, n);
                _upload.currentSize = n;
                _upload.totalSize += n;
                _upload.status = UPLOAD_FILE_WRITE;
                rw::charge(rw::cost(20.0 * (double)n));   // copying a piece out of the socket's buffer
                if (ufn) ufn();
            }

            _upload.status = UPLOAD_FILE_END;
            _upload.currentSize = 0;
            if (ufn) ufn();
        } else if (_argCount < WEBSERVER_MAX_ARGS) {
            _argNames[_argCount] = name;
            _argValues[_argCount] = String(_raw.substr(dataStart, next - dataStart).c_str());
            _argCount++;
        }

        at = next + 2;
    }
}

String WebServer::urlDecode(const String& text) {
    String out;
    out.reserve(text.length());
    for (unsigned int i = 0; i < text.length(); i++) {
        char c = text.charAt(i);
        if (c == '+') out += ' ';
        else if (c == '%' && i + 2 < text.length()) {
            char hex[3] = {text.charAt(i + 1), text.charAt(i + 2), 0};
            out += (char)strtol(hex, nullptr, 16);
            i += 2;
        } else out += c;
    }

    return out;
}

String WebServer::responseCodeToString(int code) {
    switch (code) {
    case 100: return "Continue";
    case 200: return "OK";
    case 201: return "Created";
    case 202: return "Accepted";
    case 204: return "No Content";
    case 301: return "Moved Permanently";
    case 302: return "Found";
    case 303: return "See Other";
    case 304: return "Not Modified";
    case 307: return "Temporary Redirect";
    case 400: return "Bad Request";
    case 401: return "Unauthorized";
    case 403: return "Forbidden";
    case 404: return "Not Found";
    case 405: return "Method Not Allowed";
    case 408: return "Request Time-out";
    case 413: return "Request Entity Too Large";
    case 500: return "Internal Server Error";
    case 501: return "Not Implemented";
    case 503: return "Service Unavailable";
    default: return "";
    }
}

void WebServer::parseArguments(const String& data) {
    unsigned int pos = 0;
    while (pos < data.length() && _argCount < WEBSERVER_MAX_ARGS) {
        int amp = data.indexOf('&', pos);
        String pair = data.substring(pos, amp < 0 ? data.length() : (unsigned int)amp);
        pos = amp < 0 ? data.length() : (unsigned int)amp + 1;
        if (pair.length() == 0) continue;
        int eq = pair.indexOf('=');
        _argNames[_argCount] = urlDecode(eq < 0 ? pair : pair.substring(0, (unsigned int)eq));
        _argValues[_argCount] = eq < 0 ? String("") : urlDecode(pair.substring((unsigned int)eq + 1));
        _argCount++;
    }
}

/* The request: its line, its headers, its body; false when none came in time. */
bool WebServer::readRequest() {
    uint64_t deadline = rw::now_ns() + (uint64_t)HTTP_MAX_DATA_WAIT * 1000000ull;
    String head;
    int ended = -1;
    while (ended < 0) {
        while (_client.available()) {
            head += (char)_client.read();
            if (head.length() >= 4 && head.endsWith("\r\n\r\n")) {
                ended = (int)head.length();
                break;
            }
        }

        if (ended >= 0) break;
        if (!_client.connected() || rw::now_ns() > deadline) return false;
        delay(1);
    }

    int lineEnd = head.indexOf("\r\n");
    String line = head.substring(0, (unsigned int)lineEnd);
    int sp1 = line.indexOf(' '), sp2 = line.indexOf(' ', (unsigned int)sp1 + 1);
    if (sp1 < 0 || sp2 < 0) return false;
    _method = method_of(line.substring(0, (unsigned int)sp1));
    String target = line.substring((unsigned int)sp1 + 1, (unsigned int)sp2);
    int q = target.indexOf('?');
    _uri = urlDecode(q < 0 ? target : target.substring(0, (unsigned int)q));
    _argCount = 0;
    if (q >= 0) parseArguments(target.substring((unsigned int)q + 1));

    _headerCount = 0;
    size_t bodyLength = 0;
    String contentType;
    unsigned int pos = (unsigned int)lineEnd + 2;
    while (pos < head.length()) {
        int e = head.indexOf("\r\n", pos);
        if (e < 0 || (unsigned int)e == pos) break;
        String h = head.substring(pos, (unsigned int)e);
        pos = (unsigned int)e + 2;
        int colon = h.indexOf(':');
        if (colon < 0) continue;
        String name = h.substring(0, (unsigned int)colon), value = h.substring((unsigned int)colon + 1);
        value.trim();
        if (name.equalsIgnoreCase("Content-Length")) bodyLength = (size_t)value.toInt();
        if (name.equalsIgnoreCase("Content-Type")) contentType = value;
        if (_headerCount < WEBSERVER_MAX_HEADERS) {
            _headerNames[_headerCount] = name;
            _headerValues[_headerCount] = value;
            _headerCount++;
        }
    }

    _raw.clear();
    _contentType = contentType;
    if (bodyLength > 0) {
        // byte for byte (a file sent with a form holds zero bytes, which a String would end at)
        _raw.reserve(bodyLength);
        while (_raw.size() < bodyLength) {
            while (_client.available() && _raw.size() < bodyLength) _raw.push_back((char)_client.read());
            if (_raw.size() >= bodyLength) break;
            if (!_client.connected() || rw::now_ns() > deadline) break;
            delay(1);
        }

        String body(_raw.c_str());
        if (contentType.startsWith("application/x-www-form-urlencoded")) parseArguments(body);
        if (!contentType.startsWith("multipart/form-data") && _argCount < WEBSERVER_MAX_ARGS) {
            _argNames[_argCount] = "plain";   // the raw body, as the core gives it
            _argValues[_argCount] = body;
            _argCount++;
        }
    }

    return true;
}

void WebServer::handleClient() {
    rw::charge(rw::cost(2000.0));
    if (!_client || !_client.connected()) {
        _client = _server.accept();
        if (!_client) return;
    }

    if (!readRequest()) {
        _client.stop();
        return;
    }

    _extraHeaders = String("");
    _contentLength = CONTENT_LENGTH_NOT_SET;
    _chunked = false;
    _responded = false;
    bool handled = false;
    for (size_t i = 0; i < _routes.size(); i++) {   // a handler may add routes
        Route& r = *_routes[i];
        if ((r.method != HTTP_ANY && r.method != _method) || !r.uri->canHandle(_uri, _pathArgs) || (r._filter && !r._filter(*this))) continue;
        if (_contentType.startsWith("multipart/form-data")) handleUploads(r.ufn ? r.ufn : _fileUpload);   // [wifimgr]
        if (r.fn) r.fn();
        handled = true;
        break;
    }

    if (!handled && _method == HTTP_GET) handled = serveFromStatic();   // [fs]
    if (!handled) {
        if (_notFound) _notFound();
        else send(404, "text/plain", String("Not found: ") + _uri);
    }

    if (!_responded) send(500, "text/plain", "Server Error");   // a handler that sent nothing
    finishResponse();
    _client.stop();
}

void WebServer::sendHeader(const String& name, const String& value, bool first) {
    String line = name + ": " + value + "\r\n";
    _extraHeaders = first ? line + _extraHeaders : _extraHeaders + line;
}

void WebServer::send(int code, const char* content_type, const String& content) {
    _responded = true;
    String head = String("HTTP/1.1 ") + String(code) + " " + responseCodeToString(code) + "\r\n";
    if (content_type && *content_type) head += String("Content-Type: ") + content_type + "\r\n";
    if (_cors) head += "Access-Control-Allow-Origin: *\r\n";
    _chunked = _contentLength == CONTENT_LENGTH_UNKNOWN;
    if (_chunked) head += "Transfer-Encoding: chunked\r\n";
    else head += String("Content-Length: ") + String((unsigned long)(_contentLength == CONTENT_LENGTH_NOT_SET ? content.length() : _contentLength)) + "\r\n";
    head += _extraHeaders;
    head += "Connection: close\r\n\r\n";
    _client.write(reinterpret_cast<const uint8_t*>(head.c_str()), head.length());
    if (content.length() > 0 && _method != HTTP_HEAD) sendContent(content);
}

void WebServer::chunkResponseBegin(const char* contentType) {
    setContentLength(CONTENT_LENGTH_UNKNOWN);
    send(200, contentType, String(""));
}

void WebServer::chunkResponseEnd() { finishResponse(); }

void WebServer::sendContent(const char* content, size_t size) {
    if (size == 0) return;
    if (_chunked) {
        char len[12];
        snprintf(len, sizeof len, "%x\r\n", (unsigned)size);
        _client.write(reinterpret_cast<const uint8_t*>(len), strlen(len));
    }

    _client.write(reinterpret_cast<const uint8_t*>(content), size);
    if (_chunked) _client.write(reinterpret_cast<const uint8_t*>("\r\n"), 2);
}

/* [fs] -------------------------------------------------------------- files as responses */
String WebServer::contentTypeOf(const String& path) {
    static const char* const types[][2] = {
        {".html", "text/html"}, {".htm", "text/html"}, {".css", "text/css"}, {".js", "application/javascript"},
        {".json", "application/json"}, {".png", "image/png"}, {".gif", "image/gif"}, {".jpg", "image/jpeg"},
        {".jpeg", "image/jpeg"}, {".ico", "image/x-icon"}, {".svg", "image/svg+xml"}, {".xml", "text/xml"},
        {".pdf", "application/x-pdf"}, {".zip", "application/x-zip"}, {".gz", "application/x-gzip"}, {".txt", "text/plain"}};
    for (auto& t : types)
        if (path.endsWith(t[0])) return String(t[1]);
    return String("application/octet-stream");
}

size_t WebServer::streamFile(fs::File& file, const String& contentType, const int code) {
    if (!file || file.isDirectory()) return 0;
    setContentLength(file.size());
    send(code, contentType.c_str(), String(""));
    if (_method == HTTP_HEAD) return 0;
    uint8_t buf[1436];
    size_t sent = 0;
    while (file.available() > 0) {
        size_t n = file.read(buf, sizeof buf);
        if (n == 0) break;
        sendContent(reinterpret_cast<const char*>(buf), n);
        sent += n;
    }

    return sent;
}

void WebServer::serveStatic(const char* uri, fs::FS& fs, const char* path, const char* cache_header) {
    _statics.push_back(StaticRoute{String(uri ? uri : "/"), &fs, String(path ? path : "/"), String(cache_header ? cache_header : "")});
}

bool WebServer::serveFromStatic() {
    for (auto& s : _statics) {
        if (!_uri.startsWith(s.uri)) continue;
        String rest = _uri.substring(s.uri.length());
        String file = s.path;
        if (rest.length() > 0) {
            if (!file.endsWith("/") && !rest.startsWith("/")) file += "/";
            file += rest;
        }

        if (file.endsWith("/")) file += "index.htm";
        fs::File f = s.fs->open(file, "r");
        if (f && f.isDirectory()) {
            f.close();
            file += file.endsWith("/") ? "index.htm" : "/index.htm";
            f = s.fs->open(file, "r");
        }

        if (!f && file.endsWith(".htm")) f = s.fs->open(file + "l", "r");   // index.html too
        if (!f) continue;
        if (s.cache.length() > 0) sendHeader("Cache-Control", s.cache);
        streamFile(f, contentTypeOf(String(f.path())));
        f.close();
        return true;
    }

    return false;
}

void WebServer::finishResponse() {
    if (_chunked) _client.write(reinterpret_cast<const uint8_t*>("0\r\n\r\n"), 5);
    _chunked = false;
}

String WebServer::arg(const String& name) const {
    for (int i = 0; i < _argCount; i++)
        if (_argNames[i] == name) return _argValues[i];
    return String("");
}

String WebServer::arg(int i) const { return i >= 0 && i < _argCount ? _argValues[i] : String(""); }
String WebServer::argName(int i) const { return i >= 0 && i < _argCount ? _argNames[i] : String(""); }

bool WebServer::hasArg(const String& name) const {
    for (int i = 0; i < _argCount; i++)
        if (_argNames[i] == name) return true;
    return false;
}

void WebServer::collectHeaders(const char* headerKeys[], const size_t headerKeysCount) {
    (void)headerKeys;
    (void)headerKeysCount;   // every header is kept (up to WEBSERVER_MAX_HEADERS)
}

String WebServer::header(const String& name) const {
    for (int i = 0; i < _headerCount; i++)
        if (_headerNames[i].equalsIgnoreCase(name)) return _headerValues[i];
    return String("");
}

String WebServer::header(int i) const { return i >= 0 && i < _headerCount ? _headerValues[i] : String(""); }
String WebServer::headerName(int i) const { return i >= 0 && i < _headerCount ? _headerNames[i] : String(""); }

bool WebServer::hasHeader(const String& name) const {
    for (int i = 0; i < _headerCount; i++)
        if (_headerNames[i].equalsIgnoreCase(name)) return true;
    return false;
}

/* The sketch is asked for the password that goes with the name given; what it gives must be the one given. */
bool WebServer::authenticate(THandlerFunctionAuthCheck fn) {
    String auth = header("Authorization");
    if (!fn || auth.length() == 0) return false;
    if (!auth.startsWith("Basic ")) {
        if (auth.startsWith("Digest ")) return false;   // requestAuthentication() never asks for one here
        std::unique_ptr<String> other(fn(OTHER_AUTH, auth, nullptr));
        return other != nullptr;
    }

    String text = auth.substring(6);
    text.trim();
    const std::string plain = base64::decode(text).c_str();
    const size_t colon = plain.find(':');
    if (colon == std::string::npos) return false;
    const String user(plain.substr(0, colon).c_str());
    String params[] = {String(plain.substr(colon + 1).c_str()), String("")};
    const String given = params[0];
    std::unique_ptr<String> password(fn(BASIC_AUTH, user, params));
    return password && *password == given;
}

bool WebServer::authenticate(const char* username, const char* password) {
    return authenticate([username, password](HTTPAuthMethod mode, String user, String*) -> String* {
        return mode == BASIC_AUTH && user == username ? new String(password) : nullptr;
    });
}

bool WebServer::authenticateBasicSHA1(const char* username, const char* sha1AsBase64orHex) {
    return authenticate([username, sha1AsBase64orHex](HTTPAuthMethod mode, String user, String* params) -> String* {
        if (mode != BASIC_AUTH || user != username) return nullptr;
        SHA1Builder sha;
        uint8_t hash[20];
        sha.begin();
        sha.add(params[0]);
        sha.calculate();
        sha.getBytes(hash);
        const bool hex = strlen(sha1AsBase64orHex) == 40;
        const String own = hex ? sha.toString() : base64::encode(hash, sizeof hash);
        const bool same = hex ? own.equalsIgnoreCase(sha1AsBase64orHex) : own == sha1AsBase64orHex;
        return same ? new String(params[0]) : nullptr;
    });
}

void WebServer::requestAuthentication(HTTPAuthMethod mode, const char* realm, const String& authFailMsg) {
    (void)mode;   // Basic: a digest needs MD5 the fast mode does not do here
    sendHeader("WWW-Authenticate", String("Basic realm=\"") + (realm ? realm : "Login Required") + "\"");
    send(401, "text/html", authFailMsg);
}
