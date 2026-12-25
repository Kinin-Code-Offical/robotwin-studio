/*
 * RoboTwin ESP32 simulation - [d8-8] ESP-IDF's TWAI driver (driver/twai.h): the ESP32's own CAN 2.0 controller. The
 * calls sketches use: install with the general, timing and filter configs, start/stop, transmit and receive with a
 * timeout, the status. Frames go through the transceiver wired to the TX/RX pins, onto the bus its CANH/CANL share
 * (rw_twai.cpp; the host's CAN bus model).
 */
#pragma once
#include <stdint.h>
#include <stdbool.h>
#include "Arduino.h"
#include "freertos/FreeRTOS.h"

#ifdef __cplusplus
extern "C" {
#endif

#define TWAI_FRAME_MAX_DLC 8
#define TWAI_EXTD_ID_MASK 0x1FFFFFFF
#define TWAI_STD_ID_MASK 0x7FF
#define TWAI_IO_UNUSED (-1)

#define TWAI_MSG_FLAG_NONE 0x00
#define TWAI_MSG_FLAG_EXTD 0x01
#define TWAI_MSG_FLAG_RTR 0x02
#define TWAI_MSG_FLAG_SS 0x04
#define TWAI_MSG_FLAG_SELF 0x08
#define TWAI_MSG_FLAG_DLC_NON_COMP 0x10

typedef enum { TWAI_MODE_NORMAL, TWAI_MODE_NO_ACK, TWAI_MODE_LISTEN_ONLY } twai_mode_t;
typedef enum { TWAI_STATE_STOPPED, TWAI_STATE_RUNNING, TWAI_STATE_BUS_OFF, TWAI_STATE_RECOVERING } twai_state_t;

typedef struct {
    union {
        struct {
            uint32_t extd : 1;
            uint32_t rtr : 1;
            uint32_t ss : 1;
            uint32_t self : 1;
            uint32_t dlc_non_comp : 1;
            uint32_t reserved : 27;
        };
        uint32_t flags;
    };
    uint32_t identifier;
    uint8_t data_length_code;
    uint8_t data[TWAI_FRAME_MAX_DLC];
} twai_message_t;

typedef struct {
    int controller_id;
    twai_mode_t mode;
    int tx_io;
    int rx_io;
    int clkout_io;
    int bus_off_io;
    uint32_t tx_queue_len;
    uint32_t rx_queue_len;
    uint32_t alerts_enabled;
    uint32_t clkout_divider;
    int intr_flags;
} twai_general_config_t;

typedef struct {
    uint32_t clk_src;
    uint32_t quanta_resolution_hz;
    uint32_t brp;
    uint8_t tseg_1;
    uint8_t tseg_2;
    uint8_t sjw;
    bool triple_sampling;
} twai_timing_config_t;

typedef struct {
    uint32_t acceptance_code;
    uint32_t acceptance_mask;
    bool single_filter;
} twai_filter_config_t;

typedef struct {
    twai_state_t state;
    uint32_t msgs_to_tx;
    uint32_t msgs_to_rx;
    uint32_t tx_error_counter;
    uint32_t rx_error_counter;
    uint32_t tx_failed_count;
    uint32_t rx_missed_count;
    uint32_t rx_overrun_count;
    uint32_t arb_lost_count;
    uint32_t bus_error_count;
} twai_status_info_t;

typedef void* twai_handle_t;

#define TWAI_ALERT_NONE 0x00000000
#define TWAI_ALERT_TX_IDLE 0x00000001
#define TWAI_ALERT_TX_SUCCESS 0x00000002
#define TWAI_ALERT_RX_DATA 0x00000004
#define TWAI_ALERT_BELOW_ERR_WARN 0x00000008
#define TWAI_ALERT_ERR_ACTIVE 0x00000010
#define TWAI_ALERT_RECOVERY_IN_PROGRESS 0x00000020
#define TWAI_ALERT_BUS_RECOVERED 0x00000040
#define TWAI_ALERT_ARB_LOST 0x00000080
#define TWAI_ALERT_ABOVE_ERR_WARN 0x00000100
#define TWAI_ALERT_BUS_ERROR 0x00000200
#define TWAI_ALERT_TX_FAILED 0x00000400
#define TWAI_ALERT_ERR_PASS 0x00001000
#define TWAI_ALERT_BUS_OFF 0x00002000
#define TWAI_ALERT_RX_FIFO_OVERRUN 0x00004000
#define TWAI_ALERT_TX_RETRIED 0x00008000
#define TWAI_ALERT_PERIPH_RESET 0x00010000
#define TWAI_ALERT_RX_QUEUE_FULL 0x00000800
#define TWAI_ALERT_ALL 0x0001FFFF

/* positional initializers, in the structs' order (the sketches build as C++17, where designated ones are not allowed) */
#define TWAI_GENERAL_CONFIG_DEFAULT(tx_io_num, rx_io_num, op_mode) \
    { 0, op_mode, (int)(tx_io_num), (int)(rx_io_num), TWAI_IO_UNUSED, TWAI_IO_UNUSED, 5, 5, TWAI_ALERT_NONE, 0, 0 }

/* the APB clock (80 MHz): bit rate = 80 MHz / (brp · (1 + tseg_1 + tseg_2)) */
#define TWAI_TIMING_CONFIG_25KBITS() { 0, 400000u, 128, 16, 8, 3, false }
#define TWAI_TIMING_CONFIG_50KBITS() { 0, 1000000u, 80, 15, 4, 3, false }
#define TWAI_TIMING_CONFIG_100KBITS() { 0, 2000000u, 40, 15, 4, 3, false }
#define TWAI_TIMING_CONFIG_125KBITS() { 0, 2500000u, 32, 15, 4, 3, false }
#define TWAI_TIMING_CONFIG_250KBITS() { 0, 5000000u, 16, 15, 4, 3, false }
#define TWAI_TIMING_CONFIG_500KBITS() { 0, 10000000u, 8, 15, 4, 3, false }
#define TWAI_TIMING_CONFIG_800KBITS() { 0, 20000000u, 4, 16, 8, 3, false }
#define TWAI_TIMING_CONFIG_1MBITS() { 0, 20000000u, 4, 15, 4, 3, false }

#define TWAI_FILTER_CONFIG_ACCEPT_ALL() { 0, 0xFFFFFFFFu, true }

esp_err_t twai_driver_install(const twai_general_config_t* g_config, const twai_timing_config_t* t_config, const twai_filter_config_t* f_config);
esp_err_t twai_driver_uninstall(void);
esp_err_t twai_start(void);
esp_err_t twai_stop(void);
esp_err_t twai_transmit(const twai_message_t* message, TickType_t ticks_to_wait);
esp_err_t twai_receive(twai_message_t* message, TickType_t ticks_to_wait);
esp_err_t twai_get_status_info(twai_status_info_t* status_info);
esp_err_t twai_reconfigure_alerts(uint32_t alerts_enabled, uint32_t* current_alerts);
esp_err_t twai_read_alerts(uint32_t* alerts, TickType_t ticks_to_wait);
esp_err_t twai_initiate_recovery(void);
esp_err_t twai_clear_transmit_queue(void);
esp_err_t twai_clear_receive_queue(void);

#ifdef __cplusplus
}
#endif
