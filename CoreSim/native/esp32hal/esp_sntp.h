/* [cizim-saati] ESP-IDF's SNTP client (esp_sntp.h of lwIP's port), over the world's network: rw_time_sync.cpp. */
#ifndef RW_ESP_SNTP_H
#define RW_ESP_SNTP_H
#include <stdint.h>
#include <stdbool.h>
#include <sys/time.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef enum { SNTP_SYNC_MODE_IMMED, SNTP_SYNC_MODE_SMOOTH } sntp_sync_mode_t;
typedef enum { SNTP_SYNC_STATUS_RESET, SNTP_SYNC_STATUS_COMPLETED, SNTP_SYNC_STATUS_IN_PROGRESS } sntp_sync_status_t;
typedef enum { ESP_SNTP_OPMODE_POLL, ESP_SNTP_OPMODE_LISTENONLY } esp_sntp_operatingmode_t;
#define SNTP_OPMODE_POLL ESP_SNTP_OPMODE_POLL
#define SNTP_OPMODE_LISTENONLY ESP_SNTP_OPMODE_LISTENONLY
typedef void (*sntp_sync_time_cb_t)(struct timeval* tv);

void sntp_set_sync_mode(sntp_sync_mode_t sync_mode);
sntp_sync_mode_t sntp_get_sync_mode(void);
sntp_sync_status_t sntp_get_sync_status(void);   /* COMPLETED once after each reply, then RESET again */
void sntp_set_sync_status(sntp_sync_status_t sync_status);
void sntp_set_time_sync_notification_cb(sntp_sync_time_cb_t callback);
void sntp_set_sync_interval(uint32_t interval_ms);   /* at least 15 s */
uint32_t sntp_get_sync_interval(void);
bool sntp_restart(void);
void esp_sntp_setoperatingmode(esp_sntp_operatingmode_t operating_mode);
esp_sntp_operatingmode_t esp_sntp_getoperatingmode(void);
void esp_sntp_init(void);
void esp_sntp_stop(void);
bool esp_sntp_enabled(void);
void esp_sntp_setservername(uint8_t idx, const char* server);
const char* esp_sntp_getservername(uint8_t idx);
uint8_t esp_sntp_getreachability(uint8_t idx);
void esp_sntp_servermode_dhcp(bool enable);

#ifdef __cplusplus
}
#endif

#define esp_sntp_set_sync_mode sntp_set_sync_mode
#define esp_sntp_get_sync_mode sntp_get_sync_mode
#define esp_sntp_get_sync_status sntp_get_sync_status
#define esp_sntp_set_sync_status sntp_set_sync_status
#define esp_sntp_set_time_sync_notification_cb sntp_set_time_sync_notification_cb
#define esp_sntp_set_sync_interval sntp_set_sync_interval
#define esp_sntp_get_sync_interval sntp_get_sync_interval
#define esp_sntp_restart sntp_restart
static inline void sntp_setoperatingmode(uint8_t mode) { esp_sntp_setoperatingmode((esp_sntp_operatingmode_t)mode); }
static inline void sntp_servermode_dhcp(int on) { esp_sntp_servermode_dhcp(on != 0); }
static inline void sntp_setservername(uint8_t idx, const char* server) { esp_sntp_setservername(idx, server); }
static inline const char* sntp_getservername(uint8_t idx) { return esp_sntp_getservername(idx); }
static inline void sntp_init(void) { esp_sntp_init(); }
static inline void sntp_stop(void) { esp_sntp_stop(); }
static inline bool sntp_enabled(void) { return esp_sntp_enabled(); }

#endif
