/* RoboTwin ESP32 simulation - the IDF's older ADC calibration (esp_adc_cal.h): a reading back to the pin's millivolts, by the curve the readings are made with. */
#pragma once
#include "driver/adc.h"

typedef enum { ESP_ADC_CAL_VAL_EFUSE_VREF = 0, ESP_ADC_CAL_VAL_EFUSE_TP = 1, ESP_ADC_CAL_VAL_DEFAULT_VREF = 2 } esp_adc_cal_value_t;
typedef struct {
    adc_unit_t adc_num;
    adc_atten_t atten;
    adc_bits_width_t bit_width;
    uint32_t coeff_a, coeff_b, vref;
} esp_adc_cal_characteristics_t;

esp_err_t esp_adc_cal_check_efuse(esp_adc_cal_value_t value_type);
esp_adc_cal_value_t esp_adc_cal_characterize(adc_unit_t adc_num, adc_atten_t atten, adc_bits_width_t bit_width, uint32_t default_vref, esp_adc_cal_characteristics_t* chars);
uint32_t esp_adc_cal_raw_to_voltage(uint32_t adc_reading, const esp_adc_cal_characteristics_t* chars);
esp_err_t esp_adc_cal_get_voltage(adc_channel_t channel, const esp_adc_cal_characteristics_t* chars, uint32_t* voltage);
