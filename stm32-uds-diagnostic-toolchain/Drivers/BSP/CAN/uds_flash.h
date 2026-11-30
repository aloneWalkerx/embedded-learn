#ifndef __CAN_UDS_FLASH_H
#define __CAN_UDS_FLASH_H

#include "./SYSTEM/sys/sys.h"

/* 由 uds_flash.c 实现，uds.c 只负责分发 */
/**
 * @brief  处理 0x34 请求下载服务（开始刷写）
 * @param  req: 请求数据缓冲区（包含要刷写的地址和数据总大小）
 * @param  len: 请求长度
 * @note   这是刷机三步曲的第一步。
 *         诊断仪告诉 ECU：“我要开始传新固件了，总共 xx 字节，要写到内存的 xx 地址”。
 *         ECU 收到后，会检查地址合不合法、大小有没有超过 APP 区，然后回“OK，你开始传吧”。
 */
void uds_flash_download(uint8_t *req, uint16_t len);

/**
 * @brief  处理 0x36 传输数据服务（一块一块传固件）
 * @param  req: 请求数据缓冲区（包含块序号和真正的固件代码）
 * @param  len: 请求长度
 * @note   这是刷机三步曲的第二步。
 *         诊断仪把几百 KB 的固件切成一包一包（比如每包 512 字节）发过来。
 *         每发一包，ECU 就把数据写进刚才擦好的 Flash 里，并回一个响应说“这包我收到了”。
 */
void uds_flash_transfer(uint8_t *req, uint16_t len);

/**
 * @brief  处理 0x37 退出传输服务（刷写结束）
 * @param  req: 请求数据缓冲区
 * @param  len: 请求长度
 * @note   这是刷机三步曲的最后一步。
 *         固件全部传完了，诊断仪告诉 ECU：“我传完了，你算一下总校验和吧”。
 *         ECU 会算一遍 CRC 校验，如果数据完好无损，就回“刷写成功”。
 */
void uds_flash_exit(uint8_t *req, uint16_t len);

/**
 * @brief  复位刷写状态机（清理现场）
 * @note   这不是给诊断仪用的，而是 ECU 内部自己用的。
 *         如果刷机中途断线了、超时了，或者切回默认会话了，
 *         必须调用这个函数把之前的记录（比如正在传第几包、总共要传多少）全部清零。
 *         防止下一次刷机时，状态是乱的。
 */
void uds_flash_reset(void);
#endif
