/* [adc-surucu] The IDF's older ADC driver and its calibration (driver/adc.h, esp_adc_cal.h) on the HAL's converter. */
#include "driver/adc.h"
#include "esp_adc_cal.h"
#include "rw_internal.h"

#if !defined(ROBOTWIN_RP2040) && !defined(ROBOTWIN_STM32)
/* rw_hal.cpp */
double rw_adc_volts_of(uint32_t raw12, int atten);
bool rw_hal_wifi_on();

static const uint8_t kPins[2][10] = {{36, 37, 38, 39, 32, 33, 34, 35, 255, 255}, {4, 0, 2, 15, 13, 12, 14, 27, 25, 26}};
static adc_bits_width_t g_width = ADC_WIDTH_BIT_12;

static int pin_of(int unit, int channel) { return channel >= 0 && channel < (unit == 0 ? 8 : 10) ? kPins[unit][channel] : -1; }

esp_err_t adc1_config_width(adc_bits_width_t width) {
    if (width >= ADC_WIDTH_MAX) return ESP_ERR_INVALID_ARG;
    g_width = width;
    return ESP_OK;
}

static esp_err_t attenuate(int pin, adc_atten_t atten) {
    if (pin < 0 || atten >= ADC_ATTENDB_MAX) return ESP_ERR_INVALID_ARG;
    analogSetPinAttenuation((uint8_t)pin, atten);
    return ESP_OK;
}

esp_err_t adc1_config_channel_atten(adc1_channel_t channel, adc_atten_t atten) { return attenuate(pin_of(0, channel), atten); }
esp_err_t adc2_config_channel_atten(adc2_channel_t channel, adc_atten_t atten) { return attenuate(pin_of(1, channel), atten); }

int adc1_get_raw(adc1_channel_t channel) {
    const int pin = pin_of(0, channel);
    return pin < 0 ? -1 : analogReadRaw((uint8_t)pin) >> (3 - (int)g_width);
}

esp_err_t adc2_get_raw(adc2_channel_t channel, adc_bits_width_t width, int* raw_out) {
    const int pin = pin_of(1, channel);
    if (pin < 0 || !raw_out || width >= ADC_WIDTH_MAX) return ESP_ERR_INVALID_ARG;
    if (rw_hal_wifi_on()) return ESP_ERR_TIMEOUT;   // ADC2 is Wi-Fi's while it runs
    *raw_out = analogReadRaw((uint8_t)pin) >> (3 - (int)width);
    return ESP_OK;
}

static esp_err_t pad(int pin, gpio_num_t* out) {
    if (pin < 0 || !out) return ESP_ERR_INVALID_ARG;
    *out = (gpio_num_t)pin;
    return ESP_OK;
}
esp_err_t adc1_pad_get_io_num(adc1_channel_t channel, gpio_num_t* out) { return pad(pin_of(0, channel), out); }
esp_err_t adc2_pad_get_io_num(adc2_channel_t channel, gpio_num_t* out) { return pad(pin_of(1, channel), out); }

/* The chips of the last years have their reference voltage burnt in. */
esp_err_t esp_adc_cal_check_efuse(esp_adc_cal_value_t type) { return type == ESP_ADC_CAL_VAL_EFUSE_VREF ? ESP_OK : ESP_ERR_NOT_SUPPORTED; }

esp_adc_cal_value_t esp_adc_cal_characterize(adc_unit_t unit, adc_atten_t atten, adc_bits_width_t width, uint32_t, esp_adc_cal_characteristics_t* chars) {
    if (chars) *chars = esp_adc_cal_characteristics_t{unit, atten, width, 0, 0, 1100};
    return ESP_ADC_CAL_VAL_EFUSE_VREF;
}

uint32_t esp_adc_cal_raw_to_voltage(uint32_t reading, const esp_adc_cal_characteristics_t* chars) {
    return (uint32_t)(rw_adc_volts_of(reading << (3 - (int)chars->bit_width), (int)chars->atten) * 1000.0 + 0.5);
}

esp_err_t esp_adc_cal_get_voltage(adc_channel_t channel, const esp_adc_cal_characteristics_t* chars, uint32_t* voltage) {
    if (!chars || !voltage) return ESP_ERR_INVALID_ARG;
    int raw = 0;
    if (chars->adc_num == ADC_UNIT_1) raw = adc1_get_raw((adc1_channel_t)channel) << (3 - ((int)chars->bit_width)) >> (3 - ((int)g_width));
    else if (esp_err_t e = adc2_get_raw((adc2_channel_t)channel, chars->bit_width, &raw)) return e;
    if (raw < 0) return ESP_ERR_INVALID_ARG;
    *voltage = esp_adc_cal_raw_to_voltage((uint32_t)raw, chars);
    return ESP_OK;
}
#endif
