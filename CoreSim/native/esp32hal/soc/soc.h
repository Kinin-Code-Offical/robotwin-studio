/*
 * RoboTwin ESP32 simulation - soc/soc.h's register macros on the registers the fast mode has: each is a value of its own type (rw_reg), named by its header
 * (soc/rtc_cntl_reg.h), so a sketch that reaches for another one does not compile here and runs in the hardware-compatible mode,
 * whose emulated chip has them all.
 */
#pragma once
#include <stdint.h>
#include "soc/soc_caps.h"

#ifndef BIT
#define BIT(nr) (1UL << (nr))
#endif
#ifndef BIT64
#define BIT64(nr) (1ULL << (nr))
#endif

struct rw_reg {
    uint32_t address;
};
uint32_t rw_reg_read(rw_reg r);
void rw_reg_write(rw_reg r, uint32_t value);

#define REG_READ(r) rw_reg_read(r)
#define REG_WRITE(r, v) rw_reg_write((r), (v))
#define READ_PERI_REG(r) rw_reg_read(r)
#define WRITE_PERI_REG(r, v) rw_reg_write((r), (v))
#define REG_GET_BIT(r, b) (rw_reg_read(r) & (b))
#define REG_SET_BIT(r, b) rw_reg_write((r), rw_reg_read(r) | (b))
#define REG_CLR_BIT(r, b) rw_reg_write((r), rw_reg_read(r) & ~(uint32_t)(b))
#define GET_PERI_REG_MASK(r, m) (rw_reg_read(r) & (m))
#define SET_PERI_REG_MASK(r, m) rw_reg_write((r), rw_reg_read(r) | (m))
#define CLEAR_PERI_REG_MASK(r, m) rw_reg_write((r), rw_reg_read(r) & ~(uint32_t)(m))
