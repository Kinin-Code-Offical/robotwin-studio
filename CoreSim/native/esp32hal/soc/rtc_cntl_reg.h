/* RoboTwin ESP32 simulation - the RTC controller's registers the fast mode has: the brown-out detector's switch (rw_regs.cpp). */
#pragma once
#include "soc/soc.h"

#define RTC_CNTL_BROWN_OUT_REG (rw_reg{0x3FF480D4u})
#define RTC_CNTL_BROWN_OUT_ENA (1UL << 30)
