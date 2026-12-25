/*
 * [netsrv] The core's HTTPClient for the fast mode, over WiFiClient and the world's network: begin() with an http:// URL
 * (or host, port, path), headers, GET / POST / PUT / PATCH / DELETE / sendRequest, the reply's status, headers and body
 * (Content-Length, chunked, or until the server closes), basic authorisation, timeouts, and the same error codes as the
 * core (HTTPC_ERROR_*). https:// goes through a WiFiClientSecure (WiFiClientSecure.h: the world server's service in plain;
 * in the hardware-compatible mode the core's own HTTPClient and mbedTLS run).
 */
#pragma once
#include "Arduino.h"
#include "WiFi.h"
#include "WiFiClientSecure.h"
#include <vector>

#define HTTPCLIENT_DEFAULT_TCP_TIMEOUT (5000)
#define HTTPC_ERROR_CONNECTION_REFUSED (-1)
#define HTTPC_ERROR_SEND_HEADER_FAILED (-2)
#define HTTPC_ERROR_SEND_PAYLOAD_FAILED (-3)
#define HTTPC_ERROR_NOT_CONNECTED (-4)
#define HTTPC_ERROR_CONNECTION_LOST (-5)
#define HTTPC_ERROR_NO_STREAM (-6)
#define HTTPC_ERROR_NO_HTTP_SERVER (-7)
#define HTTPC_ERROR_TOO_LESS_RAM (-8)
#define HTTPC_ERROR_ENCODING (-9)
#define HTTPC_ERROR_STREAM_WRITE (-10)
#define HTTPC_ERROR_READ_TIMEOUT (-11)

typedef enum {
    HTTP_CODE_CONTINUE = 100, HTTP_CODE_OK = 200, HTTP_CODE_CREATED = 201, HTTP_CODE_ACCEPTED = 202, HTTP_CODE_NO_CONTENT = 204,
    HTTP_CODE_MOVED_PERMANENTLY = 301, HTTP_CODE_FOUND = 302, HTTP_CODE_NOT_MODIFIED = 304, HTTP_CODE_BAD_REQUEST = 400,
    HTTP_CODE_UNAUTHORIZED = 401, HTTP_CODE_FORBIDDEN = 403, HTTP_CODE_NOT_FOUND = 404, HTTP_CODE_METHOD_NOT_ALLOWED = 405,
    HTTP_CODE_INTERNAL_SERVER_ERROR = 500, HTTP_CODE_SERVICE_UNAVAILABLE = 503
} t_http_codes;

typedef enum { HTTPC_TE_IDENTITY, HTTPC_TE_CHUNKED } transferEncoding_t;

class HTTPClient {
public:
    HTTPClient() {}
    ~HTTPClient() { end(); }

    bool begin(String url);
    bool begin(WiFiClient& client, String url);
    bool begin(String host, uint16_t port, String uri = "/");
    bool begin(WiFiClient& client, String host, uint16_t port, String uri = "/");
    void end();
    bool connected();

    void setReuse(bool reuse) { _reuse = reuse; }
    void setUserAgent(const String& userAgent) { _userAgent = userAgent; }
    void setAuthorization(const char* user, const char* password);
    void setAuthorization(const char* auth) { _auth = auth ? String(auth) : String(); }
    void setTimeout(uint16_t timeout) { _timeout = timeout; }
    void setConnectTimeout(int32_t) {}
    void useHTTP10(bool usehttp10 = true) { _http10 = usehttp10; }
    void setFollowRedirects(int) {}

    void addHeader(const String& name, const String& value, bool first = false, bool replace = true);
    void collectHeaders(const char* headerKeys[], const size_t headerKeysCount);
    void collectAllHeaders(bool collectAll = true) { _collectAll = collectAll; }
    String header(const char* name);
    String header(size_t i);
    String headerName(size_t i);
    int headers() { return (int)_collected.size(); }
    bool hasHeader(const char* name);

    int GET();
    int PATCH(uint8_t* payload, size_t size) { return sendRequest("PATCH", payload, size); }
    int PATCH(String payload) { return sendRequest("PATCH", payload); }
    int POST(uint8_t* payload, size_t size) { return sendRequest("POST", payload, size); }
    int POST(String payload) { return sendRequest("POST", payload); }
    int PUT(uint8_t* payload, size_t size) { return sendRequest("PUT", payload, size); }
    int PUT(String payload) { return sendRequest("PUT", payload); }
    int sendRequest(const char* type, String payload);
    int sendRequest(const char* type, uint8_t* payload = nullptr, size_t size = 0);

    int getSize() { return _size; }
    String getString();
    WiFiClient& getStream() { return *_client; }
    WiFiClient* getStreamPtr() { return _client; }
    int writeToStream(Stream* stream);
    String getLocation() { return header("Location"); }
    static String errorToString(int error);

private:
    struct Pair { String name, value; };
    bool connect();
    int handleHeaderResponse();
    bool readLine(String& line);
    WiFiClient _own;
    WiFiClientSecure _ownSecure;
    WiFiClient* _client = nullptr;
    String _host, _uri, _userAgent = "ESP32HTTPClient", _auth, _headers, _body;
    uint16_t _port = 80, _timeout = HTTPCLIENT_DEFAULT_TCP_TIMEOUT;
    bool _reuse = true, _http10 = false, _bodyRead = false, _canReuse = false;
    int _code = 0, _size = -1;
    transferEncoding_t _encoding = HTTPC_TE_IDENTITY;
    std::vector<Pair> _collected;
    bool _collectAll = false;
};
