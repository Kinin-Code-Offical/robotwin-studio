/* [pio] pico-sdk's hardware_pio (2.x, as Arduino-Pico has it) on RobotWin's PIO model (rw_pio.cpp): two PIO blocks of
   four state machines, 32 instruction slots each, run cycle by cycle at clk_sys / their divider. A program pioasm made
   (a .pio.h) loads and runs as on the chip. The registers are there too (pio0->txf[sm] = x, pio0->fstat, ...): each
   is a 32-bit proxy at the datasheet's offset whose reads and writes reach the model. */
#pragma once
#include <stdint.h>
#include <stdbool.h>
#include "hardware/gpio.h"
#include "hardware/pio_instructions.h"
#include "hardware/clocks.h"
#include "hardware/irq.h"

#define NUM_PIOS 2
#define NUM_PIO_STATE_MACHINES 4
#define PIO_INSTRUCTION_COUNT 32
#ifndef PICO_PIO_VERSION
#define PICO_PIO_VERSION 0
#endif

/* ------------------------------------------------------------------ registers */
struct rw_pio_reg {
    uint32_t raw;
    operator uint32_t() const;
    rw_pio_reg& operator=(uint32_t v);
    /* [esp32-linux] one register to another is read and written explicitly (a = (uint32_t)b): GCC allows no copy assignment
       of its own in the anonymous struct below, and a plain copy would skip the model's read and write */
    rw_pio_reg& operator=(const rw_pio_reg& o) = delete;
    rw_pio_reg& operator|=(uint32_t v) { return *this = (uint32_t)*this | v; }
    rw_pio_reg& operator&=(uint32_t v) { return *this = (uint32_t)*this & v; }
    rw_pio_reg& operator^=(uint32_t v) { return *this = (uint32_t)*this ^ v; }
};

typedef struct {
    rw_pio_reg clkdiv, execctrl, shiftctrl, addr, instr, pinctrl;
} pio_sm_hw_t;

typedef struct {
    rw_pio_reg inte, intf, ints;
} pio_irq_ctrl_hw_t;

typedef struct pio_hw {
    rw_pio_reg ctrl, fstat, fdebug, flevel;
    rw_pio_reg txf[NUM_PIO_STATE_MACHINES];
    rw_pio_reg rxf[NUM_PIO_STATE_MACHINES];
    rw_pio_reg irq, irq_force, input_sync_bypass, dbg_padout, dbg_padoe, dbg_cfginfo;
    rw_pio_reg instr_mem[PIO_INSTRUCTION_COUNT];
    pio_sm_hw_t sm[NUM_PIO_STATE_MACHINES];
    rw_pio_reg intr;
    union {
        struct { rw_pio_reg inte0, intf0, ints0, inte1, intf1, ints1; };
        pio_irq_ctrl_hw_t irq_ctrl[2];
    };
} pio_hw_t;

extern pio_hw_t rw_pio_hw[NUM_PIOS];
typedef pio_hw_t* PIO;
#define pio0 (&rw_pio_hw[0])
#define pio1 (&rw_pio_hw[1])
#define pio0_hw pio0
#define pio1_hw pio1
#define PIO_NUM(pio) ((uint)((pio) - rw_pio_hw))
#define PIO_INSTANCE(n) (&rw_pio_hw[(n)])

/* the SDK's register types, for code that names them */
typedef volatile uint32_t io_rw_32;
typedef const volatile uint32_t io_ro_32;
typedef volatile uint32_t io_wo_32;
typedef volatile uint16_t io_rw_16;
typedef const volatile uint16_t io_ro_16;
typedef volatile uint8_t io_rw_8;
typedef const volatile uint8_t io_ro_8;

uint32_t pio_sm_get(PIO pio, uint sm);
/* [pio] a read of part of an RX FIFO entry (the build's rewrite of `io_rw_8 *p = (io_rw_8*)&pio->rxf[sm] + 3;`): *p pops the
   entry and gives its byte(s) at that offset, as the chip's narrow read of the FIFO register does */
template <int Bits>
struct rw_pio_rxf_view {
    PIO pio;
    uint sm;
    int byte;
    rw_pio_rxf_view(PIO p, uint s, int b) : pio(p), sm(s), byte(b) {}
    uint32_t operator*() const {
        uint32_t v = pio_sm_get(pio, sm) >> (8 * byte);
        return Bits == 32 ? v : v & ((1u << Bits) - 1u);
    }
};

static inline void hw_set_bits(rw_pio_reg* r, uint32_t mask) { *r |= mask; }
static inline void hw_clear_bits(rw_pio_reg* r, uint32_t mask) { *r &= ~mask; }
static inline void hw_xor_bits(rw_pio_reg* r, uint32_t mask) { *r ^= mask; }
static inline void hw_write_masked(rw_pio_reg* r, uint32_t values, uint32_t mask) { *r = ((uint32_t)*r & ~mask) | (values & mask); }

/* register fields (the datasheet's) */
#define PIO_CTRL_SM_ENABLE_LSB 0
#define PIO_CTRL_SM_RESTART_LSB 4
#define PIO_CTRL_CLKDIV_RESTART_LSB 8
#define PIO_FSTAT_RXFULL_LSB 0
#define PIO_FSTAT_RXEMPTY_LSB 8
#define PIO_FSTAT_TXFULL_LSB 16
#define PIO_FSTAT_TXEMPTY_LSB 24
#define PIO_FDEBUG_RXSTALL_LSB 0
#define PIO_FDEBUG_RXUNDER_LSB 8
#define PIO_FDEBUG_TXOVER_LSB 16
#define PIO_FDEBUG_TXSTALL_LSB 24
#define PIO_SM0_CLKDIV_FRAC_LSB 8
#define PIO_SM0_CLKDIV_INT_LSB 16
#define PIO_SM0_EXECCTRL_STATUS_N_LSB 0
#define PIO_SM0_EXECCTRL_STATUS_N_BITS 0x0000000fu
#define PIO_SM0_EXECCTRL_STATUS_SEL_LSB 4
#define PIO_SM0_EXECCTRL_STATUS_SEL_BITS 0x00000010u
#define PIO_SM0_EXECCTRL_WRAP_BOTTOM_LSB 7
#define PIO_SM0_EXECCTRL_WRAP_BOTTOM_BITS 0x00000f80u
#define PIO_SM0_EXECCTRL_WRAP_TOP_LSB 12
#define PIO_SM0_EXECCTRL_WRAP_TOP_BITS 0x0001f000u
#define PIO_SM0_EXECCTRL_OUT_STICKY_LSB 17
#define PIO_SM0_EXECCTRL_OUT_STICKY_BITS 0x00020000u
#define PIO_SM0_EXECCTRL_INLINE_OUT_EN_LSB 18
#define PIO_SM0_EXECCTRL_INLINE_OUT_EN_BITS 0x00040000u
#define PIO_SM0_EXECCTRL_OUT_EN_SEL_LSB 19
#define PIO_SM0_EXECCTRL_OUT_EN_SEL_BITS 0x00f80000u
#define PIO_SM0_EXECCTRL_JMP_PIN_LSB 24
#define PIO_SM0_EXECCTRL_JMP_PIN_BITS 0x1f000000u
#define PIO_SM0_EXECCTRL_SIDE_PINDIR_LSB 29
#define PIO_SM0_EXECCTRL_SIDE_PINDIR_BITS 0x20000000u
#define PIO_SM0_EXECCTRL_SIDE_EN_LSB 30
#define PIO_SM0_EXECCTRL_SIDE_EN_BITS 0x40000000u
#define PIO_SM0_EXECCTRL_EXEC_STALLED_BITS 0x80000000u
#define PIO_SM0_SHIFTCTRL_AUTOPUSH_LSB 16
#define PIO_SM0_SHIFTCTRL_AUTOPUSH_BITS 0x00010000u
#define PIO_SM0_SHIFTCTRL_AUTOPULL_LSB 17
#define PIO_SM0_SHIFTCTRL_AUTOPULL_BITS 0x00020000u
#define PIO_SM0_SHIFTCTRL_IN_SHIFTDIR_LSB 18
#define PIO_SM0_SHIFTCTRL_IN_SHIFTDIR_BITS 0x00040000u
#define PIO_SM0_SHIFTCTRL_OUT_SHIFTDIR_LSB 19
#define PIO_SM0_SHIFTCTRL_OUT_SHIFTDIR_BITS 0x00080000u
#define PIO_SM0_SHIFTCTRL_PUSH_THRESH_LSB 20
#define PIO_SM0_SHIFTCTRL_PUSH_THRESH_BITS 0x01f00000u
#define PIO_SM0_SHIFTCTRL_PULL_THRESH_LSB 25
#define PIO_SM0_SHIFTCTRL_PULL_THRESH_BITS 0x3e000000u
#define PIO_SM0_SHIFTCTRL_FJOIN_TX_LSB 30
#define PIO_SM0_SHIFTCTRL_FJOIN_TX_BITS 0x40000000u
#define PIO_SM0_SHIFTCTRL_FJOIN_RX_LSB 31
#define PIO_SM0_SHIFTCTRL_FJOIN_RX_BITS 0x80000000u
#define PIO_SM0_PINCTRL_OUT_BASE_LSB 0
#define PIO_SM0_PINCTRL_OUT_BASE_BITS 0x0000001fu
#define PIO_SM0_PINCTRL_SET_BASE_LSB 5
#define PIO_SM0_PINCTRL_SET_BASE_BITS 0x000003e0u
#define PIO_SM0_PINCTRL_SIDESET_BASE_LSB 10
#define PIO_SM0_PINCTRL_SIDESET_BASE_BITS 0x00007c00u
#define PIO_SM0_PINCTRL_IN_BASE_LSB 15
#define PIO_SM0_PINCTRL_IN_BASE_BITS 0x000f8000u
#define PIO_SM0_PINCTRL_OUT_COUNT_LSB 20
#define PIO_SM0_PINCTRL_OUT_COUNT_BITS 0x03f00000u
#define PIO_SM0_PINCTRL_SET_COUNT_LSB 26
#define PIO_SM0_PINCTRL_SET_COUNT_BITS 0x1c000000u
#define PIO_SM0_PINCTRL_SIDESET_COUNT_LSB 29
#define PIO_SM0_PINCTRL_SIDESET_COUNT_BITS 0xe0000000u

/* ------------------------------------------------------------------ programs and configs */
typedef struct pio_program {
    const uint16_t* instructions;
    uint8_t length;
    int8_t origin;   /* required instruction memory origin or -1 */
    uint8_t pio_version;
} pio_program_t;

typedef struct {
    uint32_t clkdiv;
    uint32_t execctrl;
    uint32_t shiftctrl;
    uint32_t pinctrl;
} pio_sm_config;

enum pio_fifo_join { PIO_FIFO_JOIN_NONE = 0, PIO_FIFO_JOIN_TX = 1, PIO_FIFO_JOIN_RX = 2 };
enum pio_mov_status_type { STATUS_TX_LESSTHAN = 0, STATUS_RX_LESSTHAN = 1 };
enum pio_interrupt_source {
    pis_interrupt0 = 8, pis_interrupt1 = 9, pis_interrupt2 = 10, pis_interrupt3 = 11,
    pis_sm0_tx_fifo_not_full = 4, pis_sm1_tx_fifo_not_full = 5, pis_sm2_tx_fifo_not_full = 6, pis_sm3_tx_fifo_not_full = 7,
    pis_sm0_rx_fifo_not_empty = 0, pis_sm1_rx_fifo_not_empty = 1, pis_sm2_rx_fifo_not_empty = 2, pis_sm3_rx_fifo_not_empty = 3,
};
typedef enum pio_interrupt_source pio_interrupt_source_t;

static inline void sm_config_set_out_pin_base(pio_sm_config* c, uint out_base) { c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_OUT_BASE_BITS) | ((out_base & 31u) << PIO_SM0_PINCTRL_OUT_BASE_LSB); }
static inline void sm_config_set_out_pin_count(pio_sm_config* c, uint out_count) { c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_OUT_COUNT_BITS) | ((out_count & 63u) << PIO_SM0_PINCTRL_OUT_COUNT_LSB); }
static inline void sm_config_set_out_pins(pio_sm_config* c, uint out_base, uint out_count) { sm_config_set_out_pin_base(c, out_base); sm_config_set_out_pin_count(c, out_count); }
static inline void sm_config_set_set_pin_base(pio_sm_config* c, uint set_base) { c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_SET_BASE_BITS) | ((set_base & 31u) << PIO_SM0_PINCTRL_SET_BASE_LSB); }
static inline void sm_config_set_set_pin_count(pio_sm_config* c, uint set_count) { c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_SET_COUNT_BITS) | ((set_count & 7u) << PIO_SM0_PINCTRL_SET_COUNT_LSB); }
static inline void sm_config_set_set_pins(pio_sm_config* c, uint set_base, uint set_count) { sm_config_set_set_pin_base(c, set_base); sm_config_set_set_pin_count(c, set_count); }
static inline void sm_config_set_in_pin_base(pio_sm_config* c, uint in_base) { c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_IN_BASE_BITS) | ((in_base & 31u) << PIO_SM0_PINCTRL_IN_BASE_LSB); }
static inline void sm_config_set_in_pins(pio_sm_config* c, uint in_base) { sm_config_set_in_pin_base(c, in_base); }
static inline void sm_config_set_sideset_pin_base(pio_sm_config* c, uint sideset_base) {
    c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_SIDESET_BASE_BITS) | ((sideset_base & 31u) << PIO_SM0_PINCTRL_SIDESET_BASE_LSB);
}
static inline void sm_config_set_sideset_pins(pio_sm_config* c, uint sideset_base) { sm_config_set_sideset_pin_base(c, sideset_base); }
static inline void sm_config_set_sideset(pio_sm_config* c, uint bit_count, bool optional, bool pindirs) {
    c->pinctrl = (c->pinctrl & ~PIO_SM0_PINCTRL_SIDESET_COUNT_BITS) | ((bit_count & 7u) << PIO_SM0_PINCTRL_SIDESET_COUNT_LSB);
    c->execctrl = (c->execctrl & ~(PIO_SM0_EXECCTRL_SIDE_EN_BITS | PIO_SM0_EXECCTRL_SIDE_PINDIR_BITS)) |
                  ((uint32_t)optional << PIO_SM0_EXECCTRL_SIDE_EN_LSB) | ((uint32_t)pindirs << PIO_SM0_EXECCTRL_SIDE_PINDIR_LSB);
}
static inline void sm_config_set_clkdiv_int_frac8(pio_sm_config* c, uint32_t div_int, uint8_t div_frac8) {
    c->clkdiv = ((uint32_t)div_frac8 << PIO_SM0_CLKDIV_FRAC_LSB) | ((div_int & 0xffffu) << PIO_SM0_CLKDIV_INT_LSB);
}
static inline void sm_config_set_clkdiv_int_frac(pio_sm_config* c, uint16_t div_int, uint8_t div_frac) { sm_config_set_clkdiv_int_frac8(c, div_int, div_frac); }
static inline void pio_calculate_clkdiv8_from_float(float div, uint32_t* div_int, uint8_t* div_frac8) {
    *div_int = (uint16_t)div;
    *div_frac8 = *div_int == 0 ? 0 : (uint8_t)((div - (float)*div_int) * (1u << 8u));
}
static inline void pio_calculate_clkdiv_from_float(float div, uint16_t* div_int, uint8_t* div_frac) {
    uint32_t i;
    pio_calculate_clkdiv8_from_float(div, &i, div_frac);
    *div_int = (uint16_t)i;
}
static inline void sm_config_set_clkdiv(pio_sm_config* c, float div) {
    uint32_t i;
    uint8_t f;
    pio_calculate_clkdiv8_from_float(div, &i, &f);
    sm_config_set_clkdiv_int_frac8(c, i, f);
}
static inline void sm_config_set_wrap(pio_sm_config* c, uint wrap_target, uint wrap) {
    c->execctrl = (c->execctrl & ~(PIO_SM0_EXECCTRL_WRAP_TOP_BITS | PIO_SM0_EXECCTRL_WRAP_BOTTOM_BITS)) |
                  ((wrap_target & 31u) << PIO_SM0_EXECCTRL_WRAP_BOTTOM_LSB) | ((wrap & 31u) << PIO_SM0_EXECCTRL_WRAP_TOP_LSB);
}
static inline void sm_config_set_jmp_pin(pio_sm_config* c, uint pin) { c->execctrl = (c->execctrl & ~PIO_SM0_EXECCTRL_JMP_PIN_BITS) | ((pin & 31u) << PIO_SM0_EXECCTRL_JMP_PIN_LSB); }
static inline void sm_config_set_in_shift(pio_sm_config* c, bool shift_right, bool autopush, uint push_threshold) {
    c->shiftctrl = (c->shiftctrl & ~(PIO_SM0_SHIFTCTRL_IN_SHIFTDIR_BITS | PIO_SM0_SHIFTCTRL_AUTOPUSH_BITS | PIO_SM0_SHIFTCTRL_PUSH_THRESH_BITS)) |
                   ((uint32_t)shift_right << PIO_SM0_SHIFTCTRL_IN_SHIFTDIR_LSB) | ((uint32_t)autopush << PIO_SM0_SHIFTCTRL_AUTOPUSH_LSB) |
                   ((push_threshold & 0x1fu) << PIO_SM0_SHIFTCTRL_PUSH_THRESH_LSB);
}
static inline void sm_config_set_out_shift(pio_sm_config* c, bool shift_right, bool autopull, uint pull_threshold) {
    c->shiftctrl = (c->shiftctrl & ~(PIO_SM0_SHIFTCTRL_OUT_SHIFTDIR_BITS | PIO_SM0_SHIFTCTRL_AUTOPULL_BITS | PIO_SM0_SHIFTCTRL_PULL_THRESH_BITS)) |
                   ((uint32_t)shift_right << PIO_SM0_SHIFTCTRL_OUT_SHIFTDIR_LSB) | ((uint32_t)autopull << PIO_SM0_SHIFTCTRL_AUTOPULL_LSB) |
                   ((pull_threshold & 0x1fu) << PIO_SM0_SHIFTCTRL_PULL_THRESH_LSB);
}
static inline void sm_config_set_fifo_join(pio_sm_config* c, enum pio_fifo_join join) {
    c->shiftctrl = (c->shiftctrl & ~(PIO_SM0_SHIFTCTRL_FJOIN_TX_BITS | PIO_SM0_SHIFTCTRL_FJOIN_RX_BITS)) | ((uint32_t)join << PIO_SM0_SHIFTCTRL_FJOIN_TX_LSB);
}
static inline void sm_config_set_out_special(pio_sm_config* c, bool sticky, bool has_enable_pin, uint enable_pin_index) {
    c->execctrl = (c->execctrl & ~(PIO_SM0_EXECCTRL_OUT_STICKY_BITS | PIO_SM0_EXECCTRL_INLINE_OUT_EN_BITS | PIO_SM0_EXECCTRL_OUT_EN_SEL_BITS)) |
                  ((uint32_t)sticky << PIO_SM0_EXECCTRL_OUT_STICKY_LSB) | ((uint32_t)has_enable_pin << PIO_SM0_EXECCTRL_INLINE_OUT_EN_LSB) |
                  ((enable_pin_index & 31u) << PIO_SM0_EXECCTRL_OUT_EN_SEL_LSB);
}
static inline void sm_config_set_mov_status(pio_sm_config* c, enum pio_mov_status_type status_sel, uint status_n) {
    c->execctrl = (c->execctrl & ~(PIO_SM0_EXECCTRL_STATUS_SEL_BITS | PIO_SM0_EXECCTRL_STATUS_N_BITS)) |
                  ((uint32_t)status_sel << PIO_SM0_EXECCTRL_STATUS_SEL_LSB) | ((status_n & 15u) << PIO_SM0_EXECCTRL_STATUS_N_LSB);
}
static inline pio_sm_config pio_get_default_sm_config(void) {
    pio_sm_config c = {0, 0, 0, 0};
    sm_config_set_clkdiv_int_frac8(&c, 1, 0);
    sm_config_set_wrap(&c, 0, 31);
    sm_config_set_in_shift(&c, true, false, 32);
    sm_config_set_out_shift(&c, true, false, 32);
    return c;
}

/* ------------------------------------------------------------------ the model (rw_pio.cpp) */
static inline uint pio_get_index(PIO pio) { return PIO_NUM(pio); }
static inline uint pio_get_funcsel(PIO pio) { return pio_get_index(pio) ? GPIO_FUNC_PIO1 : GPIO_FUNC_PIO0; }
static inline PIO pio_get_instance(uint instance) { return PIO_INSTANCE(instance); }
static inline uint pio_get_gpio_base(PIO pio) { (void)pio; return 0; }
static inline uint pio_get_dreq(PIO pio, uint sm, bool is_tx) { return pio_get_index(pio) * 8u + (is_tx ? 0u : 4u) + sm; }
static inline uint pio_get_irq_num(PIO pio, uint irqn) { return PIO0_IRQ_0 + 2u * pio_get_index(pio) + irqn; }

bool pio_can_add_program(PIO pio, const pio_program_t* program);
bool pio_can_add_program_at_offset(PIO pio, const pio_program_t* program, uint offset);
int pio_add_program(PIO pio, const pio_program_t* program);
int pio_add_program_at_offset(PIO pio, const pio_program_t* program, uint offset);
void pio_remove_program(PIO pio, const pio_program_t* program, uint loaded_offset);
void pio_clear_instruction_memory(PIO pio);
static inline int pio_set_gpio_base(PIO pio, uint gpio_base) { (void)pio; return gpio_base == 0 ? 0 : -1; }

void pio_sm_claim(PIO pio, uint sm);
void pio_claim_sm_mask(PIO pio, uint sm_mask);
void pio_sm_unclaim(PIO pio, uint sm);
int pio_claim_unused_sm(PIO pio, bool required);
bool pio_sm_is_claimed(PIO pio, uint sm);
bool pio_claim_free_sm_and_add_program(const pio_program_t* program, PIO* pio, uint* sm, uint* offset);
static inline bool pio_claim_free_sm_and_add_program_for_gpio_range(const pio_program_t* program, PIO* pio, uint* sm, uint* offset,
                                                                    uint gpio_base, uint gpio_count, bool set_gpio_base) {
    (void)gpio_base; (void)gpio_count; (void)set_gpio_base;
    return pio_claim_free_sm_and_add_program(program, pio, sm, offset);
}
void pio_remove_program_and_unclaim_sm(const pio_program_t* program, PIO pio, uint sm, uint offset);

int pio_sm_set_config(PIO pio, uint sm, const pio_sm_config* config);
int pio_sm_init(PIO pio, uint sm, uint initial_pc, const pio_sm_config* config);
void pio_sm_set_enabled(PIO pio, uint sm, bool enabled);
void pio_set_sm_mask_enabled(PIO pio, uint32_t mask, bool enabled);
void pio_sm_restart(PIO pio, uint sm);
void pio_restart_sm_mask(PIO pio, uint32_t mask);
void pio_sm_clkdiv_restart(PIO pio, uint sm);
void pio_clkdiv_restart_sm_mask(PIO pio, uint32_t mask);
void pio_enable_sm_mask_in_sync(PIO pio, uint32_t mask);
void pio_sm_exec(PIO pio, uint sm, uint instr);
bool pio_sm_is_exec_stalled(PIO pio, uint sm);
void pio_sm_exec_wait_blocking(PIO pio, uint sm, uint instr);
uint8_t pio_sm_get_pc(PIO pio, uint sm);
void pio_sm_set_wrap(PIO pio, uint sm, uint wrap_target, uint wrap);
void pio_sm_set_out_pins(PIO pio, uint sm, uint out_base, uint out_count);
void pio_sm_set_set_pins(PIO pio, uint sm, uint set_base, uint set_count);
void pio_sm_set_in_pins(PIO pio, uint sm, uint in_base);
void pio_sm_set_sideset_pins(PIO pio, uint sm, uint sideset_base);
void pio_sm_set_jmp_pin(PIO pio, uint sm, uint pin);
void pio_sm_set_clkdiv_int_frac8(PIO pio, uint sm, uint32_t div_int, uint8_t div_frac8);
static inline void pio_sm_set_clkdiv_int_frac(PIO pio, uint sm, uint16_t div_int, uint8_t div_frac) { pio_sm_set_clkdiv_int_frac8(pio, sm, div_int, div_frac); }
static inline void pio_sm_set_clkdiv(PIO pio, uint sm, float div) {
    uint32_t i;
    uint8_t f;
    pio_calculate_clkdiv8_from_float(div, &i, &f);
    pio_sm_set_clkdiv_int_frac8(pio, sm, i, f);
}
void pio_sm_set_pins(PIO pio, uint sm, uint32_t pin_values);
void pio_sm_set_pins_with_mask(PIO pio, uint sm, uint32_t pin_values, uint32_t pin_mask);
void pio_sm_set_pindirs_with_mask(PIO pio, uint sm, uint32_t pin_dirs, uint32_t pin_mask);
int pio_sm_set_consecutive_pindirs(PIO pio, uint sm, uint pin_base, uint pin_count, bool is_out);
static inline void pio_gpio_init(PIO pio, uint pin) { gpio_set_function(pin, (enum gpio_function)pio_get_funcsel(pio)); }

void pio_sm_put(PIO pio, uint sm, uint32_t data);
uint32_t pio_sm_get(PIO pio, uint sm);
void pio_sm_put_blocking(PIO pio, uint sm, uint32_t data);
uint32_t pio_sm_get_blocking(PIO pio, uint sm);
bool pio_sm_is_rx_fifo_full(PIO pio, uint sm);
bool pio_sm_is_rx_fifo_empty(PIO pio, uint sm);
uint pio_sm_get_rx_fifo_level(PIO pio, uint sm);
bool pio_sm_is_tx_fifo_full(PIO pio, uint sm);
bool pio_sm_is_tx_fifo_empty(PIO pio, uint sm);
uint pio_sm_get_tx_fifo_level(PIO pio, uint sm);
void pio_sm_clear_fifos(PIO pio, uint sm);
void pio_sm_drain_tx_fifo(PIO pio, uint sm);

bool pio_interrupt_get(PIO pio, uint pio_interrupt_num);
void pio_interrupt_clear(PIO pio, uint pio_interrupt_num);
void pio_set_irqn_source_enabled(PIO pio, uint irq_index, enum pio_interrupt_source source, bool enabled);
void pio_set_irqn_source_mask_enabled(PIO pio, uint irq_index, uint32_t source_mask, bool enabled);
static inline void pio_set_irq0_source_enabled(PIO pio, enum pio_interrupt_source source, bool enabled) { pio_set_irqn_source_enabled(pio, 0, source, enabled); }
static inline void pio_set_irq1_source_enabled(PIO pio, enum pio_interrupt_source source, bool enabled) { pio_set_irqn_source_enabled(pio, 1, source, enabled); }
static inline void pio_set_irq0_source_mask_enabled(PIO pio, uint32_t source_mask, bool enabled) { pio_set_irqn_source_mask_enabled(pio, 0, source_mask, enabled); }
static inline void pio_set_irq1_source_mask_enabled(PIO pio, uint32_t source_mask, bool enabled) { pio_set_irqn_source_mask_enabled(pio, 1, source_mask, enabled); }
