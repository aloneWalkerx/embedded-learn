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

/**
 * @brief  处理 0x34 请求下载服务（申请开始刷写）
 * @param  req: 请求缓冲区（如 34 00 44 08 01 00 00 00 01 00）
 * @param  len: 请求长度
 * @note   诊断仪说：“我要从地址 A 开始，下载大小为 S 的固件，你同意吗？”
 *         这个函数负责检查权限、解析地址和大小，并检查地址是否越界。
 */
void uds_flash_download(uint8_t *req, uint16_t len)
{
    // alfid: 地址和长度的格式；addr_len: 地址占几字节；size_len: 大小占几字节；i: 循环变量
    uint8_t alfid, addr_len, size_len, i;
    // addr: 要写入的起始地址；size: 固件总大小
    uint32_t addr = 0, size = 0;
    // 正响应：74 + 3 字节
    uint8_t r[4];

    // 最短 3 字节：34 + ALFID + 至少 1 字节地址/长度
    if (len < 3) {uds_nrc(SID_DL_REQUEST, NRC_LENGTH); return; }

    // 只允许编程会话（10 02）或扩展会话（10 03）；默认会话 → 0x22（条件不满足）
    if (uds_session() != SESS_PROGRAM && uds_session() != SESS_EXTENDED) {
        uds_nrc(SID_DL_REQUEST, NRC_COND); return;
    }

    // 没过 27 安全访问 → 0x33（没授权就不许写 Flash）
    if (!uds_unlocked()) {uds_nrc(SID_DL_REQUEST, NRC_SEC_DENIED); return; }

    // 地址长度格式标识（Address And Length Format Identifier）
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

    // 地址和长度都是大端（高位在前），逐字节左移 8 位拼出来
    for (i = 0; i < addr_len; i++)addr = (addr << 8) | req[3 + i];
    for (i = 0; i < size_len; i++)size = (size << 8) | req[3 + addr_len + i];

    // 先判 size 与 base，避免 addr + size 在 uint32 里回绕
    // 四道门：地址不低于 APP_ADDR（别写掉 BOOT）、长度不小于 8、起点不越过 APP 区末尾、剩余空间够放 size（用减法避免溢出）
    if (addr < APP_ADDR || size < DL_MIN_SIZE ||
    addr > (APP_ADDR +APP_SIZE_MAX) ||
    size > (APP_ADDR +APP_SIZE_MAX -addr)) {
        uds_nrc(SID_DL_REQUEST, NRC_RANGE); return;
    }

    /* 检查全过，才登记这次下载 */
    // 允许后面的 0x36 进来
    s_active = 1;
    // 写到哪
    s_base = addr;
    // 一共写多少（含末尾 4 字节 CRC）
    s_size = size;
    // 当前写到第几字节
    s_offset = 0;
    // 首块序号是 0（和 PC 端约好的，不是 1）
    s_seq = 0;

    // 0x34 + 0x40 = 0x74（正响应）
    r[0] = (uint8_t) (SID_DL_REQUEST +UDS_POS_RESP_OFFSET);
    // 长度格式：2 字节（告诉 PC 后面的数字用 2 个字节表示）
    r[1] = DL_LENFMT_2BYTE;
    // maxNumberOfBlockLength = 512 + 2：那 2 字节是 0x36 的 SID 和块序号，PC 看到 514 就知道每块数据最多给 512
    // 高字节 0x02
    r[2] = (uint8_t) ((DL_MAX_BLOCK_DATA +2) >> 8);
    // 低字节 0x02
    r[3] = (uint8_t) ((DL_MAX_BLOCK_DATA +2) & 0xFF);
    isotp_send(r, 4);
}

/**
 * @brief  处理 0x36 传输数据服务（一块一块接收固件并写入 Flash）
 * @param  req: 请求缓冲区（如 36 01 xx xx xx ...）
 * @param  len: 请求长度
 * @note   诊断仪把固件切块发来。这个函数负责核对块序号、把数据补全到4字节、
 *         写进Flash，并回复“这块我收到了”。
 */
void uds_flash_transfer(uint8_t *req, uint16_t len)
{
    // 这一块真正带了多少数据字节
    uint16_t dl;
    // 补到 4 的倍数之后的长度
    uint32_t n4;
    // 正响应：76 + 块序号
    uint8_t r[2];

    // 没见过 0x34 就来 0x36，属于序列错误 → 0x24
    if (!s_active) {uds_nrc(SID_TRANSFER, NRC_SEQUENCE); return; }

    // 最短 2 字节：36 + 块序号
    if (len < 2) {uds_nrc(SID_TRANSFER, NRC_LENGTH); return; }

    // 序号必须连续，1 之后回绕到 0
    // 丢帧、乱序、或 PC 从 1 开始编号，都会在这儿吃 0x73，让 PC 重发这块
    if (req[1] != s_seq) {uds_nrc(SID_TRANSFER, NRC_BLOCK_SEQ); return; }

    // 扣掉 SID 和块序号这 2 字节
    dl = (uint16_t) (len - 2);

    // 空块没意义；超过 512 会把 s_stage[516] 写爆 —— 都算长度错
    if (dl == 0 || dl > DL_MAX_BLOCK_DATA) {
        uds_nrc(SID_TRANSFER, NRC_LENGTH); return;
    }

    // 写超声明长度 → 0x31（地址/长度超范围）
    if (s_offset + dl > s_size) {uds_nrc(SID_TRANSFER, NRC_RANGE); return; }

    // 尾部补 0 到 4 字节对齐
    // 先整块填 0xFF（= 擦除后的状态），再把真实数据盖上去：补 0xFF 而不是补 0，才不会在 Flash 里留一串 0x00
    memset(s_stage, 0xFF, sizeof (s_stage));
    memcpy(s_stage, &req[2], dl);

    // 向上取整到 4 的倍数：(dl+3) & ~3，13 → 16、16 → 16
    n4 = ((uint32_t)dl + 3u) & ~3u;

    // 真正写 Flash；失败就退出下载状态并回 0x72（一般编程失败）
    if (flash_program(s_base + s_offset, s_stage, n4) != FLASH_OK) {
        s_active = 0;
        uds_nrc(SID_TRANSFER, NRC_GENERAL_FAIL);
        return;
    }

    // 偏移按"真实数据长度"推进，而不是补 0 之后的 n4 ——这样补的字节不占用户长度，最后一块才不会算多
    s_offset += dl;

    // 0~255 循环回绕
    s_seq = (uint8_t) ((s_seq + 1) & 0xFFu);

    // 正响应：76 + 回显刚收到的块序号，PC 拿它核对
    // 0x36 + 0x40 = 0x76
    r[0] = (uint8_t) (SID_TRANSFER +UDS_POS_RESP_OFFSET);
    r[1] = req[1];
    isotp_send(r, 2);
}

/**
 * @brief  处理 0x37 退出传输服务（刷写收尾）
 * @param  req: 请求缓冲区
 * @param  len: 请求长度
 * @note   诊断仪说：“我传完了，收尾吧”。
 *         此时 ECU 需要检查：你之前说总共要传 1000 字节，现在真的传满 1000 字节了吗？
 *         如果传满了，就把最后 4 个字节（CRC 校验码）摘出来保存好，然后回复“收工”。
 */
void uds_flash_exit(uint8_t *req, uint16_t len)
{
    // 正响应长度只有 1 字节：77 (0x37 + 0x40)
    uint8_t r[1];

    // 这个服务不带参数；(void) 一下，免得编译器告警"参数没用"
    (void)len;

    // 没见过 0x34 就发 0x37 → 序列错 0x24（没开始下载，怎么退出？）
    if (!s_active) {uds_nrc(SID_TRANSFER_EXIT, NRC_SEQUENCE); return; }

    // 声明长度和已写长度不一致，说明还没传完，不能收尾 → 0x24
    // s_size 是 0x34 时声明要传的总大小，s_offset 是实际已经传了并写入的大小
    if (s_offset != s_size) {
        //还没传完，不能收尾
        uds_nrc(SID_TRANSFER_EXIT, NRC_SEQUENCE); return;
    }

    // 从 Flash 尾部取回 4 字节 CRC
    // 固件总大小包含了末尾的 4 字节 CRC，所以先记下总长度
    g_fw_len = s_offset;

    // 至少写满 4 字节才有 CRC 可取
    if (s_offset >= 4) {
        // 末尾 4 字节按小端拼成 32 位（PC 端就是这么追加的）
        // s_base 是起始地址，s_offset - 4u 就是指向最后 4 个字节的位置
        uint32_t tail = * (volatile uint32_t *) (s_base + s_offset - 4u);
        g_fw_crc = tail;                            // 保存这个 CRC 值，供后面的 flash_check_app() 校验用

        //有效固件长度要减掉这 4 字节：校验只算前面的真代码，不算 CRC 自己
        g_fw_len = s_offset - 4u;
    }

    // 下载结束，把状态复位
    s_active = 0;                                   // 状态机回到空闲，下次 0x36 必须重新经历 0x34

    // 0x37 + 0x40 = 0x77（正响应）
    r[0] = (uint8_t) (SID_TRANSFER_EXIT +UDS_POS_RESP_OFFSET);

    // 发送 1 个字节的正响应：77
    isotp_send(r, 1);
}
