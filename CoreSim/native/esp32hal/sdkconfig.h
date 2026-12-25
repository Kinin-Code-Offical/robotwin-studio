/* RoboTwin ESP32 simulation - the settings of Arduino-ESP32's IDF build that sketches ask about (Arduino.h has the target's own). */
#ifndef RW_SDKCONFIG_H
#define RW_SDKCONFIG_H
#ifndef CONFIG_IDF_TARGET_ESP32
#define CONFIG_IDF_TARGET_ESP32 1
#define CONFIG_IDF_TARGET "esp32"
#endif
#ifndef CONFIG_FREERTOS_HZ
#define CONFIG_FREERTOS_HZ 1000
#endif
#define CONFIG_FREERTOS_NUMBER_OF_CORES 2
#define CONFIG_ESP_DEFAULT_CPU_FREQ_MHZ 240
#define CONFIG_XTAL_FREQ 40
#define CONFIG_ESP_WIFI_ENABLED 1
#endif
