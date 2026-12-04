/* [d8-8] ESP-IDF's TWAI driver on the host's CAN bus model (driver/twai.h). The host keeps the controller (queues,
   error counters, acceptance filter); a call that waits polls it once a tick, as a task blocked on the driver's queue. */
#include "driver/twai.h"
#include "esp_system.h"
#include "rw_internal.h"
#include "freertos/task.h"
#include <string.h>

namespace {
bool g_installed = false;
bool g_running = false;
uint32_t g_alerts_enabled = 0;

struct Frame {
    uint32_t id;
    uint32_t flags;
    uint8_t dlc;
    uint8_t data[8];
};

/* Polls until it answers 1 or the ticks run out (portMAX_DELAY: for ever); 0 is "not yet", < 0 an error. */
template <typename F>
int wait_for(TickType_t ticks, F once) {
    for (TickType_t waited = 0;; waited++) {
        int rc = once();
        if (rc != 0) return rc;
        if (ticks != portMAX_DELAY && waited >= ticks) return 0;
        vTaskDelay(1);
    }
}
}  // namespace

extern "C" {

esp_err_t twai_driver_install(const twai_general_config_t* g, const twai_timing_config_t* t, const twai_filter_config_t* f) {
    if (!g || !t || !f) return ESP_ERR_INVALID_ARG;
    if (g_installed) return ESP_ERR_INVALID_STATE;
    uint32_t div = t->brp * (1u + t->tseg_1 + t->tseg_2);
    struct {
        int32_t tx, rx, mode;
        uint32_t bitrate, code, mask;
        int32_t single, txq, rxq;
    } in = {g->tx_io, g->rx_io, (int32_t)g->mode, div ? 80000000u / div : 0u, f->acceptance_code, f->acceptance_mask, f->single_filter ? 1 : 0,
            (int32_t)g->tx_queue_len, (int32_t)g->rx_queue_len};
    if (rw::radio(RW_RADIO_TWAI_INSTALL, &in, sizeof in, nullptr, 0) != 0) return ESP_ERR_INVALID_ARG;
    g_installed = true;
    g_running = false;
    g_alerts_enabled = g->alerts_enabled;
    return ESP_OK;
}

esp_err_t twai_driver_uninstall(void) {
    if (!g_installed || g_running) return ESP_ERR_INVALID_STATE;
    rw::radio(RW_RADIO_TWAI_UNINSTALL, nullptr, 0, nullptr, 0);
    g_installed = false;
    return ESP_OK;
}

esp_err_t twai_start(void) {
    if (!g_installed || g_running) return ESP_ERR_INVALID_STATE;
    rw::radio(RW_RADIO_TWAI_START, nullptr, 0, nullptr, 0);
    g_running = true;
    return ESP_OK;
}

esp_err_t twai_stop(void) {
    if (!g_installed || !g_running) return ESP_ERR_INVALID_STATE;
    rw::radio(RW_RADIO_TWAI_STOP, nullptr, 0, nullptr, 0);
    g_running = false;
    return ESP_OK;
}

esp_err_t twai_transmit(const twai_message_t* m, TickType_t ticks) {
    if (!m || m->data_length_code > 15) return ESP_ERR_INVALID_ARG;
    if (!g_installed || !g_running) return ESP_ERR_INVALID_STATE;
    Frame f;
    f.id = m->identifier;
    f.flags = m->flags;
    f.dlc = m->data_length_code;
    memcpy(f.data, m->data, 8);
    int rc = wait_for(ticks, [&] { return rw::radio(RW_RADIO_TWAI_TRANSMIT, &f, sizeof f, nullptr, 0); });
    if (rc == 1) return ESP_OK;
    if (rc == -2) return ESP_ERR_NOT_SUPPORTED;   // listen-only
    return ESP_ERR_TIMEOUT;   // the transmit queue stayed full
}

esp_err_t twai_receive(twai_message_t* m, TickType_t ticks) {
    if (!m) return ESP_ERR_INVALID_ARG;
    if (!g_installed) return ESP_ERR_INVALID_STATE;
    Frame f;
    int rc = wait_for(ticks, [&] { return rw::radio(RW_RADIO_TWAI_RECEIVE, nullptr, 0, &f, sizeof f); });
    if (rc != 1) return ESP_ERR_TIMEOUT;
    memset(m, 0, sizeof *m);
    m->flags = f.flags;
    m->identifier = f.id;
    m->data_length_code = f.dlc;
    memcpy(m->data, f.data, 8);
    return ESP_OK;
}

esp_err_t twai_get_status_info(twai_status_info_t* s) {
    if (!s) return ESP_ERR_INVALID_ARG;
    if (!g_installed) return ESP_ERR_INVALID_STATE;
    uint32_t out[10] = {0};
    rw::radio(RW_RADIO_TWAI_STATUS, nullptr, 0, out, sizeof out);
    s->state = (twai_state_t)out[0];
    s->msgs_to_tx = out[1];
    s->msgs_to_rx = out[2];
    s->tx_error_counter = out[3];
    s->rx_error_counter = out[4];
    s->tx_failed_count = out[5];
    s->rx_missed_count = out[6];
    s->rx_overrun_count = out[6];
    s->arb_lost_count = out[7];
    s->bus_error_count = out[8];
    return ESP_OK;
}

esp_err_t twai_reconfigure_alerts(uint32_t alerts_enabled, uint32_t* current_alerts) {
    if (!g_installed) return ESP_ERR_INVALID_STATE;
    g_alerts_enabled = alerts_enabled;
    if (current_alerts) *current_alerts = 0;
    return ESP_OK;
}

/* The alerts the host raised since the last read, of those enabled (TX_SUCCESS, TX_FAILED, RX_DATA, RX_QUEUE_FULL, TX_IDLE). */
esp_err_t twai_read_alerts(uint32_t* alerts, TickType_t ticks) {
    if (!alerts) return ESP_ERR_INVALID_ARG;
    if (!g_installed) return ESP_ERR_INVALID_STATE;
    uint32_t got = 0;
    int rc = wait_for(ticks, [&] {
        uint32_t a = 0;
        rw::radio(RW_RADIO_TWAI_ALERTS, nullptr, 0, &a, sizeof a);
        got |= a & g_alerts_enabled;
        return got != 0 ? 1 : 0;
    });
    *alerts = got;
    return rc == 1 ? ESP_OK : ESP_ERR_TIMEOUT;
}

esp_err_t twai_initiate_recovery(void) { return g_installed ? ESP_ERR_INVALID_STATE : ESP_ERR_INVALID_STATE; }

esp_err_t twai_clear_transmit_queue(void) {
    if (!g_installed) return ESP_ERR_INVALID_STATE;
    rw::radio(RW_RADIO_TWAI_CLEAR, nullptr, 0, nullptr, 0);
    return ESP_OK;
}

esp_err_t twai_clear_receive_queue(void) {
    if (!g_installed) return ESP_ERR_INVALID_STATE;
    twai_message_t m;
    while (twai_receive(&m, 0) == ESP_OK) {
    }
    return ESP_OK;
}

}  // extern "C"

namespace rw {
/* every chip reset: the driver is gone (the host forgets its controller with the radio reset) */
void hal_twai_reset() {
    g_installed = false;
    g_running = false;
    g_alerts_enabled = 0;
}
}  // namespace rw
