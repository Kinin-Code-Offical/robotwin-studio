/* esp_log.h: ESP_LOGE … ESP_LOGV (esp32-hal.h), at the core's own level: errors and warnings. */
#pragma once
#include "Arduino.h"

typedef enum { ESP_LOG_NONE, ESP_LOG_ERROR, ESP_LOG_WARN, ESP_LOG_INFO, ESP_LOG_DEBUG, ESP_LOG_VERBOSE } esp_log_level_t;
static inline void esp_log_level_set(const char* tag, esp_log_level_t level) { (void)tag; (void)level; }
static inline esp_log_level_t esp_log_level_get(const char* tag) { (void)tag; return ESP_LOG_WARN; }
static inline uint32_t esp_log_timestamp(void) { return (uint32_t)millis(); }
