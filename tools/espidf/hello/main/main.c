// [d8-3] ESP-IDF's own API, no Arduino: GPIO2 blinks every 100 ms (gpio_set_level, vTaskDelay) and each blink is
// counted on the console (printf on UART0). RealIdfTests checks both from the emulated chip.
#include <stdio.h>
#include "driver/gpio.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

void app_main(void)
{
    printf("rw idf hello: app_main\n");
    gpio_reset_pin(GPIO_NUM_2);
    gpio_set_direction(GPIO_NUM_2, GPIO_MODE_OUTPUT);
    for (int n = 1;; n++) {
        gpio_set_level(GPIO_NUM_2, n & 1);
        printf("blink %d\n", n);
        vTaskDelay(pdMS_TO_TICKS(100));
    }
}
