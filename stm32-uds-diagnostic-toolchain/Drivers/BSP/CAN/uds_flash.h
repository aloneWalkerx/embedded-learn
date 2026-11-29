#ifndef __CAN_FLASH_H
#define __CAN_FLASH_H

#include "./SYSTEM/sys/sys.h"

/* 由 uds_flash.c 实现，uds.c 只负责分发 */
void uds_flash_download(uint8_t *req, uint16_t len);
void uds_flash_transfer(uint8_t *req, uint16_t len);
void uds_flash_exit(uint8_t *req, uint16_t len);
void uds_flash_reset(void);
#endif
