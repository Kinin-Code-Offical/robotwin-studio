/* FreeRTOS event groups: 24 flags several tasks wait on. */
#ifndef RW_FREERTOS_EVENT_GROUPS_H
#define RW_FREERTOS_EVENT_GROUPS_H
#include "FreeRTOS.h"
#include "timers.h"

typedef struct rw_event_group* EventGroupHandle_t;
typedef EventGroupHandle_t xEventGroupHandle;
typedef TickType_t EventBits_t;

#ifndef BIT0
#define BIT0 0x00000001u
#define BIT1 0x00000002u
#define BIT2 0x00000004u
#define BIT3 0x00000008u
#define BIT4 0x00000010u
#define BIT5 0x00000020u
#define BIT6 0x00000040u
#define BIT7 0x00000080u
#define BIT8 0x00000100u
#define BIT9 0x00000200u
#define BIT10 0x00000400u
#define BIT11 0x00000800u
#define BIT12 0x00001000u
#define BIT13 0x00002000u
#define BIT14 0x00004000u
#define BIT15 0x00008000u
#define BIT16 0x00010000u
#define BIT17 0x00020000u
#define BIT18 0x00040000u
#define BIT19 0x00080000u
#define BIT20 0x00100000u
#define BIT21 0x00200000u
#define BIT22 0x00400000u
#define BIT23 0x00800000u
#endif

#ifdef __cplusplus
extern "C" {
#endif
EventGroupHandle_t xEventGroupCreate(void);
EventGroupHandle_t xEventGroupCreateStatic(StaticEventGroup_t* pxEventGroupBuffer);
void vEventGroupDelete(EventGroupHandle_t xEventGroup);
EventBits_t xEventGroupWaitBits(EventGroupHandle_t xEventGroup, EventBits_t uxBitsToWaitFor, BaseType_t xClearOnExit,
                                BaseType_t xWaitForAllBits, TickType_t xTicksToWait);
EventBits_t xEventGroupSetBits(EventGroupHandle_t xEventGroup, EventBits_t uxBitsToSet);
BaseType_t xEventGroupSetBitsFromISR(EventGroupHandle_t xEventGroup, EventBits_t uxBitsToSet, BaseType_t* pxHigherPriorityTaskWoken);
EventBits_t xEventGroupClearBits(EventGroupHandle_t xEventGroup, EventBits_t uxBitsToClear);
BaseType_t xEventGroupClearBitsFromISR(EventGroupHandle_t xEventGroup, EventBits_t uxBitsToClear);
EventBits_t xEventGroupGetBits(EventGroupHandle_t xEventGroup);
EventBits_t xEventGroupGetBitsFromISR(EventGroupHandle_t xEventGroup);
EventBits_t xEventGroupSync(EventGroupHandle_t xEventGroup, EventBits_t uxBitsToSet, EventBits_t uxBitsToWaitFor, TickType_t xTicksToWait);
#ifdef __cplusplus
}
#endif
#endif
