/*
 * RoboTwin ESP32 simulation - the IDF's NVS partition calls sketches make (nvs_flash.h): init and deinit (nothing to do:
 * the board's flash is always there), erase (every NVS key gone: Preferences, the saved Wi-Fi network).
 */
#ifndef RW_NVS_FLASH_H
#define RW_NVS_FLASH_H
#include "Arduino.h"
#define ESP_ERR_NVS_BASE 0x1100
#define ESP_ERR_NVS_NO_FREE_PAGES (ESP_ERR_NVS_BASE + 0x0d)
#define ESP_ERR_NVS_NEW_VERSION_FOUND (ESP_ERR_NVS_BASE + 0x10)
#ifdef __cplusplus
extern "C" {
#endif
esp_err_t nvs_flash_init(void);
esp_err_t nvs_flash_deinit(void);
esp_err_t nvs_flash_erase(void);
#ifdef __cplusplus
}
#endif
#endif
