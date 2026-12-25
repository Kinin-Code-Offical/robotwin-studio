/* FreeRTOS stream buffers: bytes from one task or interrupt to one other. */
#ifndef RW_FREERTOS_STREAM_BUFFER_H
#define RW_FREERTOS_STREAM_BUFFER_H
#include "FreeRTOS.h"

typedef struct rw_stream_buffer* StreamBufferHandle_t;

#ifdef __cplusplus
extern "C" {
#endif
StreamBufferHandle_t rw_stream_buffer_create(size_t size, size_t trigger, BaseType_t messages, uint8_t* storage, StaticStreamBuffer_t* at);
void vStreamBufferDelete(StreamBufferHandle_t xStreamBuffer);
size_t xStreamBufferSend(StreamBufferHandle_t xStreamBuffer, const void* pvTxData, size_t xDataLengthBytes, TickType_t xTicksToWait);
size_t xStreamBufferSendFromISR(StreamBufferHandle_t xStreamBuffer, const void* pvTxData, size_t xDataLengthBytes, BaseType_t* pxHigherPriorityTaskWoken);
size_t xStreamBufferReceive(StreamBufferHandle_t xStreamBuffer, void* pvRxData, size_t xBufferLengthBytes, TickType_t xTicksToWait);
size_t xStreamBufferReceiveFromISR(StreamBufferHandle_t xStreamBuffer, void* pvRxData, size_t xBufferLengthBytes, BaseType_t* pxHigherPriorityTaskWoken);
size_t xStreamBufferBytesAvailable(StreamBufferHandle_t xStreamBuffer);
size_t xStreamBufferSpacesAvailable(StreamBufferHandle_t xStreamBuffer);
size_t xStreamBufferNextMessageLengthBytes(StreamBufferHandle_t xStreamBuffer);
BaseType_t xStreamBufferIsFull(StreamBufferHandle_t xStreamBuffer);
BaseType_t xStreamBufferIsEmpty(StreamBufferHandle_t xStreamBuffer);
BaseType_t xStreamBufferReset(StreamBufferHandle_t xStreamBuffer);
BaseType_t xStreamBufferSetTriggerLevel(StreamBufferHandle_t xStreamBuffer, size_t xTriggerLevel);
#ifdef __cplusplus
}
#endif

#define xStreamBufferCreate(xBufferSizeBytes, xTriggerLevelBytes) rw_stream_buffer_create((xBufferSizeBytes), (xTriggerLevelBytes), pdFALSE, NULL, NULL)
#define xStreamBufferCreateStatic(xBufferSizeBytes, xTriggerLevelBytes, pucStorage, pxStatic) \
    rw_stream_buffer_create((xBufferSizeBytes), (xTriggerLevelBytes), pdFALSE, (pucStorage), (pxStatic))
#endif
