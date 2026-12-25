/*
 * RoboTwin ESP32 simulation - the core's ArduinoOTA: begin() announces the board on the network as the core does (mDNS _arduino._tcp on port 3232) and
 * handle() looks for an upload. No uploader reaches the simulated board, so none of its callbacks run.
 */
#pragma once
#include <functional>
#include "ESPmDNS.h"
#include "Update.h"
#include "WiFi.h"

typedef enum { OTA_IDLE, OTA_WAITAUTH, OTA_RUNUPDATE } ota_state_t;
typedef enum { OTA_AUTH_ERROR, OTA_BEGIN_ERROR, OTA_CONNECT_ERROR, OTA_RECEIVE_ERROR, OTA_END_ERROR } ota_error_t;

class ArduinoOTAClass {
public:
    typedef std::function<void(void)> THandlerFunction;
    typedef std::function<void(ota_error_t)> THandlerFunction_Error;
    typedef std::function<void(unsigned int, unsigned int)> THandlerFunction_Progress;

    ArduinoOTAClass& setPort(uint16_t port) { _port = port; return *this; }
    ArduinoOTAClass& setHostname(const char* hostname) { _hostname = hostname; return *this; }
    String getHostname() { return _hostname; }
    ArduinoOTAClass& setPassword(const char* password) { _auth = password && *password; return *this; }
    ArduinoOTAClass& setPasswordHash(const char* password) { return setPassword(password); }
    ArduinoOTAClass& setPartitionLabel(const char* label) { _label = label; return *this; }
    String getPartitionLabel() { return _label; }
    ArduinoOTAClass& setRebootOnSuccess(bool reboot) { (void)reboot; return *this; }
    ArduinoOTAClass& setMdnsEnabled(bool enabled) { _mdns = enabled; return *this; }
    ArduinoOTAClass& onPrepare(THandlerFunction fn) { _prepare = fn; return *this; }
    ArduinoOTAClass& onStart(THandlerFunction fn) { _start = fn; return *this; }
    ArduinoOTAClass& onEnd(THandlerFunction fn) { _end = fn; return *this; }
    ArduinoOTAClass& onError(THandlerFunction_Error fn) { _error = fn; return *this; }
    ArduinoOTAClass& onProgress(THandlerFunction_Progress fn) { _progress = fn; return *this; }
    void begin();
    void end();
    void handle() { delayMicroseconds(20); }
    int getCommand() { return U_FLASH; }
    void setTimeout(int timeoutInMillis) { (void)timeoutInMillis; }

private:
    uint16_t _port = 3232;
    bool _auth = false, _mdns = true, _begun = false;
    String _hostname, _label;
    THandlerFunction _prepare, _start, _end;
    THandlerFunction_Error _error;
    THandlerFunction_Progress _progress;
};
extern ArduinoOTAClass ArduinoOTA;
