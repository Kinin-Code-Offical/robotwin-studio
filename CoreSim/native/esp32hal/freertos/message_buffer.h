/* FreeRTOS message buffers: stream buffers that keep each message whole (4 bytes of length before it). */
#ifndef RW_FREERTOS_MESSAGE_BUFFER_H
#define RW_FREERTOS_MESSAGE_BUFFER_H
#include "stream_buffer.h"

typedef StreamBufferHandle_t MessageBufferHandle_t;
typedef StaticStreamBuffer_t StaticMessageBuffer_t;

#define xMessageBufferCreate(xBufferSizeBytes) rw_stream_buffer_create((xBufferSizeBytes), 0, pdTRUE, NULL, NULL)
#define xMessageBufferCreateStatic(xBufferSizeBytes, pucStorage, pxStatic) rw_stream_buffer_create((xBufferSizeBytes), 0, pdTRUE, (pucStorage), (pxStatic))
#define vMessageBufferDelete vStreamBufferDelete
#define xMessageBufferSend xStreamBufferSend
#define xMessageBufferSendFromISR xStreamBufferSendFromISR
#define xMessageBufferReceive xStreamBufferReceive
#define xMessageBufferReceiveFromISR xStreamBufferReceiveFromISR
#define xMessageBufferIsFull xStreamBufferIsFull
#define xMessageBufferIsEmpty xStreamBufferIsEmpty
#define xMessageBufferReset xStreamBufferReset
#define xMessageBufferSpaceAvailable xStreamBufferSpacesAvailable
#define xMessageBufferSpacesAvailable xStreamBufferSpacesAvailable
#define xMessageBufferNextLengthBytes xStreamBufferNextMessageLengthBytes
#endif
