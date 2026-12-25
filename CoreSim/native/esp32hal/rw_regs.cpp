/*
 * [sde-yazmac] The registers a sketch may write in the fast mode (soc/soc.h). RTC_CNTL_BROWN_OUT_REG: sketches switch the brown-out
 * detector off against resets on a weak supply; the chip then runs on until its supply is under what its datasheet lets it work at,
 * and the host does so (Esp32CoSimulation). Every start switches the detector on again, as the core's start-up does.
 */
#include "soc/soc.h"
#include "rw_internal.h"

static uint32_t g_brown_out = 0x40000000u;

uint32_t rw_reg_read(rw_reg r) { return r.address == 0x3FF480D4u ? g_brown_out : 0; }

void rw_reg_write(rw_reg r, uint32_t value) {
    if (r.address != 0x3FF480D4u) return;
    g_brown_out = value;
    const int32_t on = (value >> 30) & 1;
    rw::radio(RW_RADIO_BROWN_OUT, &on, 4, nullptr, 0);
}
