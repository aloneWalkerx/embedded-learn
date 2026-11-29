/**
 ******************************************************************
 * @file        uds_flash.c
 * @author      <aloneWalker>
 * @version     V1.0
 * @date        2026-11-29
 * @brief       UDS 刷写三件套 0x34 / 0x36 / 0x37
 ******************************************************************
 * @attention
 *
 * 实验平台:正点原子 M144Z-M4最小系统板STM32F407
 * 本文件遵循正点原子例程的文件格式：宏在 .h，.c 只使用宏
 *
 ******************************************************************
 */

#include "./BSP/CAN/uds.h"
#include "./BSP/CAN/isotp.h"
#include "./BSP/CAN/diag_cfg.h"
#include "./BSP/CAN/flash.h"
#include <string.h>
#include "./BSP/CAN/uds_flash.h"

extern uint32_t g_fw_len;
extern uint32_t g_fw_crc;

/* 每个 36 请求里默认能带多少字节数据（由 34 应答告诉 PC） */
/* 每块数据上限来自 diag_cfg.h 的 DL_MAX_BLOCK_DATA */
/* 应答里报的是 512+2=514：0x36 请求头还占 SID 和块序号各 1 字节 */

//是否在下载中
static uint8_t s_active = 0;
//目标地址
static uint32_t s_base = 0;
//声明总长度
static uint32_t s_size = 0;
//已写偏移
static uint32_t s_offset = 0;
//期望的块序号
static uint8_t s_seq = 0;
//4 字节对齐暂存
static uint8_t s_stage[DL_MAX_BLOCK_DATA +4];

void uds_flash_reset(void)
{
    //未在下载：0x36 来了直接回 0x24
    s_active = 0;
    //目标地址清零
    s_base = 0;
    //声明长度清零
    s_size = 0;
    //已写偏移清零
    s_offset = 0;
    //下一个期望的块序号回到 0
    s_seq = 0;
}

void uds_flash_download(uint8_t *req, uint16_t len)
{
    uint8_t alfid, addr_len, size_len, i;
    uint32_t addr = 0, size = 0;
    //正响应：74 + 3 字节
    uint8_t r[4];

    //最短 3 字节：34 + ALFID + 至少 1 字节地址/长度
    if (len < 3) {uds_nrc(SID_DL_REQUEST, NRC_LENGTH); return; }
    //只允许编程会话（10 02）或扩展会话（10 03）；默认会话 → 0x22
    if (uds_session() != SESS_PROGRAM && uds_session() != SESS_EXTENDED) {
        uds_nrc(SID_DL_REQUEST, NRC_COND); return;
    }
    // 没过 27 安全访问 → 0x33（没授权就不许写 Flash）
    if (!uds_unlocked()) {uds_nrc(SID_DL_REQUEST, NRC_SEC_DENIED); return; }
    //地址长度格式标识
    alfid = req[2];
    // 低 4 位 = 地址占几个字节；0x44 的低 4 位是 4
    addr_len = (uint8_t) (alfid & DL_NIBBLE_MASK);
    // 高 4 位 = 长度占几个字节；0x44 的高 4 位也是 4
    size_len = (uint8_t) (alfid >> DL_NIBBLE_SHIFT);

    // 两种字段都只支持 1~4 字节；请求总长还得装得下它们
    if (addr_len == 0 || addr_len > 4 || size_len == 0 || size_len > 4 ||
    len < (uint16_t) (3 + addr_len + size_len)) {
        uds_nrc(SID_DL_REQUEST, NRC_LENGTH); return;
    }

    //地址和长度都是大端（高位在前），逐字节左移 8 位拼出来
    for (i = 0; i < addr_len; i++)addr = (addr << 8) | req[3 + i];
    for (i = 0; i < size_len; i++)size = (size << 8) | req[3 + addr_len + i];

    //先判 size 与 base，避免 addr + size 在 uint32 里回绕
    //四道门：地址不低于 APP_ADDR（别写掉 BOOT）、长度不小于 8、起点不越过 APP 区末尾、剩余空间够放 size（用减法避免溢出）
    if (addr < APP_ADDR || size < DL_MIN_SIZE ||
    addr > (APP_ADDR +APP_SIZE_MAX) ||
    size > (APP_ADDR +APP_SIZE_MAX -addr)) {
        uds_nrc(SID_DL_REQUEST, NRC_RANGE); return;
    }

    /* 检查全过，才登记这次下载 */
    //允许后面的 0x36 进来
    s_active = 1;
    //写到哪
    s_base = addr;
    // 一共写多少（含末尾 4 字节 CRC）
    s_size = size;
    //当前写到第几字节
    s_offset = 0;
    //首块序号是 0（和 PC 端约好的，不是 1）
    s_seq = 0;
    //0x34+0x40=74
    r[0] = (uint8_t) (SID_DL_REQUEST +UDS_POS_RESP_OFFSET);
    //长度格式：2 字节
    r[1] = DL_LENFMT_2BYTE;
    // maxNumberOfBlockLength = 512 + 2：那 2 字节是 0x36 的 SID 和块序号，PC 看到 514 就知道每块数据最多给 512
    //高字节 0x02
    r[2] = (uint8_t) ((DL_MAX_BLOCK_DATA +2) >> 8);
    //低字节 0x02
    r[3] = (uint8_t) ((DL_MAX_BLOCK_DATA +2) & 0xFF);
    isotp_send(r, 4);
}
