/*
 * RoboTwin ESP32 simulation - the core's HTTP server (WebServer.h), the API sketches use: handlers registered with on()
 * for a path (and a method) and onNotFound(), handleClient() serving one request at a time over the world's TCP
 * (WiFiServer / WiFiClient: another board, or the world's network), the request's method, URI, query and form arguments
 * and headers, and a response with its status, headers and content: sized, or chunked with CONTENT_LENGTH_UNKNOWN and
 * sendContent(). Basic authentication; CORS. A file sent with a form (multipart/form-data) reaches the route's upload
 * handler in pieces (upload()), as the core hands it over. Files of LittleFS or SPIFFS go out with streamFile() and
 * serveStatic() ([fs]). See WebServer.cpp.
 */
#pragma once
#include <functional>
#include <string>
#include <vector>
#include "Arduino.h"
#include "WiFi.h"
#include "FS.h"
#include "Uri.h"
#include <memory>

typedef enum {
    HTTP_DELETE = 0,
    HTTP_GET = 1,
    HTTP_HEAD = 2,
    HTTP_POST = 3,
    HTTP_PUT = 4,
    HTTP_CONNECT = 5,
    HTTP_OPTIONS = 6,
    HTTP_TRACE = 7,
    HTTP_PATCH = 28,
    HTTP_ANY = 255,
} HTTPMethod;

enum HTTPAuthMethod { BASIC_AUTH, DIGEST_AUTH, OTHER_AUTH };

#define CONTENT_LENGTH_UNKNOWN ((size_t)-1)
#define CONTENT_LENGTH_NOT_SET ((size_t)-2)
#define HTTP_MAX_DATA_WAIT 5000   /* ms to wait for the request's data */
#define WEBSERVER_MAX_ARGS 32
/* [wifimgr] a file sent with a form (multipart/form-data), in pieces, to the handler given as on()'s fourth argument */
enum HTTPUploadStatus { UPLOAD_FILE_START, UPLOAD_FILE_WRITE, UPLOAD_FILE_END, UPLOAD_FILE_ABORTED };
#ifndef HTTP_UPLOAD_BUFLEN
#define HTTP_UPLOAD_BUFLEN 1436
#endif
typedef struct {
    HTTPUploadStatus status;
    String filename;
    String name;
    String type;
    size_t totalSize;
    size_t currentSize;
    uint8_t buf[HTTP_UPLOAD_BUFLEN];
} HTTPUpload;
#define WEBSERVER_MAX_HEADERS 24

class WebServer;
/* What on() gives back: the route, which setFilter() may close to some requests. */
class RequestHandler {
public:
    typedef std::function<bool(WebServer&)> FilterFunction;
    RequestHandler& setFilter(FilterFunction filter) {
        _filter = filter;
        return *this;
    }

protected:
    FilterFunction _filter;
    friend class WebServer;
};

class WebServer {
public:
    typedef std::function<void(void)> THandlerFunction;
    /* the password a name goes with (a new String the server deletes), or null: user, realm's parameters */
    typedef std::function<String*(HTTPAuthMethod mode, String enteredUsernameOrReq, String extraParams[])> THandlerFunctionAuthCheck;

    WebServer(int port = 80);
    WebServer(IPAddress addr, int port = 80);
    ~WebServer();

    void begin();
    void begin(uint16_t port);
    void handleClient();
    void close();
    void stop() { close(); }

    RequestHandler& on(const Uri& uri, THandlerFunction handler) { return on(uri, HTTP_ANY, handler); }
    RequestHandler& on(const Uri& uri, HTTPMethod method, THandlerFunction fn) { return on(uri, method, fn, nullptr); }
    RequestHandler& on(const Uri& uri, HTTPMethod method, THandlerFunction fn, THandlerFunction ufn);
    void onNotFound(THandlerFunction fn) { _notFound = fn; }
    void onFileUpload(THandlerFunction fn) { _fileUpload = fn; }
    HTTPUpload& upload() { return _upload; }

    String uri() const { return _uri; }
    HTTPMethod method() const { return _method; }
    WiFiClient& client() { return _client; }

    /* what stood in the path's braces, or in the expression's groups */
    String pathArg(unsigned int i) const { return i < _pathArgs.size() ? _pathArgs[i] : String(""); }
    String arg(const String& name) const;
    String arg(int i) const;
    String argName(int i) const;
    int args() const { return _argCount; }
    bool hasArg(const String& name) const;

    void collectHeaders(const char* headerKeys[], const size_t headerKeysCount);
    String header(const String& name) const;
    String header(int i) const;
    String headerName(int i) const;
    int headers() const { return _headerCount; }
    bool hasHeader(const String& name) const;
    String hostHeader() const { return header("Host"); }

    bool authenticate(THandlerFunctionAuthCheck fn);
    bool authenticate(const char* username, const char* password);
    bool authenticateBasicSHA1(const char* username, const char* sha1AsBase64orHex);
    void requestAuthentication(HTTPAuthMethod mode = BASIC_AUTH, const char* realm = NULL, const String& authFailMsg = String(""));

    void send(int code, const char* content_type = NULL, const String& content = String(""));
    void send(int code, char* content_type, const String& content) { send(code, (const char*)content_type, content); }
    void send(int code, const String& content_type, const String& content) { send(code, content_type.c_str(), content); }
    void send(int code, const char* content_type, const char* content) { send(code, content_type, String(content)); }
    void send_P(int code, PGM_P content_type, PGM_P content) { send(code, content_type, String(content)); }
    void send_P(int code, PGM_P content_type, PGM_P content, size_t contentLength) { send(code, content_type, String(content, (unsigned int)contentLength)); }
    void setContentLength(const size_t contentLength) { _contentLength = contentLength; }
    void sendHeader(const String& name, const String& value, bool first = false);
    void sendContent(const String& content) { sendContent(content.c_str(), content.length()); }
    void sendContent(const char* content, size_t size);
    /* a response in pieces of any length: begun, written, ended by the handler */
    void chunkResponseBegin(const char* contentType = "text/plain");
    void chunkWrite(const char* data, size_t length) { sendContent(data, length); }
    void chunkResponseEnd();
    void sendContent_P(PGM_P content) { sendContent(String(content)); }
    void sendContent_P(PGM_P content, size_t size) { sendContent(content, size); }
    /* [fs] a file as the response: its size as the length, the bytes in pieces; the bytes sent */
    size_t streamFile(fs::File& file, const String& contentType, const int code = 200);
    /* [fs] requests under uri answered from the file system: uri + rest -> path + rest (a folder: its index.htm(l)) */
    void serveStatic(const char* uri, fs::FS& fs, const char* path, const char* cache_header = NULL);
    static String contentTypeOf(const String& path);
    void enableCORS(bool value = true) { _cors = value; }
    void enableCrossOrigin(bool value = true) { enableCORS(value); }
    void enableDelay(bool value) { (void)value; }

    static String urlDecode(const String& text);
    static String responseCodeToString(int code);

private:
    struct Route : RequestHandler {
        std::unique_ptr<Uri> uri;
        HTTPMethod method;
        THandlerFunction fn;
        THandlerFunction ufn;
    };
    void handleUploads(const THandlerFunction& ufn);
    bool serveFromStatic();
    struct StaticRoute {
        String uri;
        fs::FS* fs;
        String path;
        String cache;
    };
    std::vector<StaticRoute> _statics;

    bool readRequest();
    void parseArguments(const String& data);
    void finishResponse();

    WiFiServer _server;
    WiFiClient _client;
    std::vector<std::unique_ptr<Route>> _routes;
    std::vector<String> _pathArgs;
    THandlerFunction _notFound;
    THandlerFunction _fileUpload;
    HTTPUpload _upload;
    std::string _raw;            /* the request's body, byte for byte */
    String _contentType;
    String _uri;
    HTTPMethod _method = HTTP_ANY;
    String _argNames[WEBSERVER_MAX_ARGS], _argValues[WEBSERVER_MAX_ARGS];
    int _argCount = 0;
    String _headerNames[WEBSERVER_MAX_HEADERS], _headerValues[WEBSERVER_MAX_HEADERS];
    int _headerCount = 0;
    String _extraHeaders;
    size_t _contentLength = CONTENT_LENGTH_NOT_SET;
    bool _chunked = false;
    bool _responded = false;
    bool _cors = false;
};
