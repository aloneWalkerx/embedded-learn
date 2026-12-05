// 引入系统基础库
using System;
// 引入文件读写库（用于读取本地 .bin 或 .hex 文件）
using System.IO;

// 命名空间
namespace EcuTool
{
    /// <summary>
    /// 固件镜像：读 .bin / Intel HEX → 4 字节对齐 → 补 0xFF →
    /// 算 STM32 硬件 CRC32 → 把 CRC 追加到末尾（小端）。
    /// 与 ECU 侧 flash_check_app 的约定一致：CRC 存在最后 4 字节。
    /// </summary>
    public class FirmwareImage
    {
        /// <summary>真正写进 Flash 的数据：4 字节对齐 + 末尾 4 字节 CRC</summary>
        // 这里存放的是最终要发给 ECU 的“终极形态”字节数组。包含了补齐的 0xFF 和最后的 CRC。
        public byte[] Data { get; private set; } = Array.Empty<byte>();

        /// <summary>原始长度（不含补齐、不含 CRC），界面显示用</summary>
        // 记录你原本文件的大小（比如 10.5KB），用于在界面上显示“原始大小”。
        public uint PureLength { get; private set; }

        /// <summary>补 0xFF 对齐后算出的 CRC（不含 CRC 自身）</summary>
        // 记录计算出来的校验码。
        public uint Crc32 { get; private set; }

        /// <summary>APP 区基址：0x08000000 + 64KB Boot</summary>
        // 告诉程序，这段代码未来要烧录到 Flash 的哪个地址去。默认从 0x08010000 开始。
        public uint BaseAddress { get; private set; } = 0x08010000;

        // 静态工厂方法：传入文件路径，自动读取并处理，返回一个处理好的固件对象。
        public static FirmwareImage Load(string path, uint baseAddr = 0x08010000)
        {
            // 获取文件的扩展名，并转成小写（比如 .HEX 变成 .hex）
            string ext = Path.GetExtension(path).ToLowerInvariant();

            // 如果是 .hex 文件，就调用 ParseHex 解析；如果是 .bin 文件，直接读成字节数组。
            byte[] raw = ext == ".hex" ? ParseHex(path) : File.ReadAllBytes(path);
            // 把读出来的原始数据交给 FromBytes 去进行后续的“整形”。
            return FromBytes(raw, baseAddr);
        }

        // 核心处理函数：把原始的 byte 数组，变成符合 STM32 硬件要求的 byte 数组。
        public static FirmwareImage FromBytes(byte[] raw, uint baseAddr)
        {
            // 实例化一个固件对象
            var img = new FirmwareImage { BaseAddress = baseAddr };
            // 记录原始大小
            img.PureLength = (uint)raw.Length;

            // ① 补 0xFF 到 4 字节对齐（Flash 按字编程，非 4 倍数的尾巴写不进去）
            // 比如文件是 11 个字节。STM32 要求每次最少写 4 个字节。
            // (11 + 3) / 4 = 3，3 * 4 = 12。所以最终需要补到 12 个字节。
            int pad = ((raw.Length + 3) / 4) * 4;
            // 创建一个补齐后大小的新数组 body
            var body = new byte[pad];
            // 把原始数据拷进去
            Array.Copy(raw, body, raw.Length);
            // 剩下的空位，全部填 0xFF（因为 Flash 擦除后的物理状态就是 0xFF，填 0xFF 效率最高）
            for (int i = raw.Length; i < pad; i++) body[i] = 0xFF;

            // ② CRC 算在“补齐后”的数据上（ECU 擦除后也是 0xFF，两边才一致）
            // 为什么要算在补齐后的数据上？因为 ECU 最终存进 Flash 里的数据，就是补过 0xFF 的。
            // 如果只算原始数据，ECU 那边算出来的 CRC 会跟电脑上算的不一样，导致校验失败。
            img.Crc32 = Crc32Hw(body, pad);

            // ③ 末尾追加 4 字节 CRC（小端）
            // 最终的数组大小 = 补齐后的长度 + 4 字节 CRC
            var padded = new byte[pad + 4];
            Array.Copy(body, padded, pad);
            // 把算出来的 4 字节 CRC 放在数组最后。
            // 这样发给 ECU 的时候，最后 4 个字节就是校验码，ECU 会提取出来保存。
            BitConverter.GetBytes(img.Crc32).CopyTo(padded, pad);
            // 把处理好的终极数据存起来
            img.Data = padded;
            return img;
        }

        // ============================================================
        // Intel HEX 解析
        // ============================================================
        // 专门解析 .hex 文件的函数。.hex 里面全是文本，包含了地址、数据和校验。
        private static byte[] ParseHex(string path)
        {
            // 读取所有行
            var lines = File.ReadAllLines(path);
            // 准备一个字典，键是地址，值是字节。用 SortedDictionary 是为了让地址自动从小到大排序。
            var result = new System.Collections.Generic.SortedDictionary<uint, byte>();
            // 基地址（偏移量）
            uint baseAddr = 0;

            // 一行一行读取
            foreach (var line in lines)
            {
                // 忽略空行或者不是以冒号开头的行
                if (string.IsNullOrWhiteSpace(line) || line[0] != ':') continue;

                // 去掉冒号，把后面的十六进制字符串转成字节数组
                byte[] rec = HexToBytes(line.Substring(1));
                if (rec.Length < 5) continue;

                // rec[0] 是本行数据长度
                int len = rec[0];
                // rec[1] 和 rec[2] 是偏移地址的高低位
                uint addr = (uint)((rec[1] << 8) | rec[2]);
                // rec[3] 是记录类型
                int type = rec[3];

                // 根据记录类型处理
                switch (type)
                {
                    // 数据
                    case 0x00:
                        // 把本行的每个字节，按照地址存入字典中
                        for (int i = 0; i < len; i++)
                            result[baseAddr + addr + (uint)i] = rec[4 + i];
                        break;
                    // 文件结束
                    case 0x01:
                        // 读到文件结束符，直接跳转到 done 标签
                        goto done;
                    // 扩展段地址（×16）
                    case 0x02:
                        // 更新基地址
                        baseAddr = (uint)(((rec[4] << 8) | rec[5]) << 4);
                        break;
                    // 扩展线性地址（×65536）
                    case 0x04:
                        // 更新基地址
                        baseAddr = (uint)(((rec[4] << 8) | rec[5]) << 16);
                        break;
                }
            }
        done:
            // 解析完成后，需要把字典里的碎片拼成一个连续的数组。
            // 找最小地址和最大地址
            uint min = uint.MaxValue, max = 0;
            foreach (var kv in result)
            {
                if (kv.Key < min) min = kv.Key;
                if (kv.Key > max) max = kv.Key;
            }

            // 创建一个大小为 (最大地址 - 最小地址 + 1) 的数组
            var buf = new byte[max - min + 1];
            // 默认全填 0xFF（因为中间可能有空洞，也就是没数据的地址，Flash 里必须是 0xFF）
            for (int i = 0; i < buf.Length; i++) buf[i] = 0xFF;
            // 把字典里的真实数据填进去
            foreach (var kv in result) buf[kv.Key - min] = kv.Value;
            return buf;
        }

        // 工具函数：把十六进制字符串转成字节数组
        private static byte[] HexToBytes(string s)
        {
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++)
                b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        // ============================================================
        // STM32 硬件 CRC32：多项式 0x04C11DB7、初值 0xFFFFFFFF、
        // MSB first、无反射、无输出异或。
        // 和 .NET 自带的 CRC32 不一样，必须手写才能和 STM32 对上。
        // ============================================================
        public static uint Crc32Hw(byte[] data, int len)
        {
            // 初始值固定为 0xFFFFFFFF（跟 STM32 硬件寄存器一样）
            uint crc = 0xFFFFFFFFu;
            // 每次吃 4 个字节
            for (int i = 0; i < len; i += 4)
            {
                // 把 4 个字节拼成一个 32 位的整数
                uint w = 0;
                for (int k = 0; k < 4; k++)
                {
                    int idx = i + k;
                    // 如果超出长度，补 0
                    uint b = idx < len ? data[idx] : 0u;
                    // 小端拼装
                    w |= b << (8 * k);
                }

                // 异或进 CRC
                crc ^= w;
                // 逐位进行 32 次模 2 除法运算
                for (int b = 0; b < 32; b++)
                    // 最高位是 1 就左移并异或多项式，是 0 就只左移
                    crc = (crc & 0x80000000u) != 0
                        ? (crc << 1) ^ 0x04C11DB7u
                        : (crc << 1);
            }
            return crc;
        }
    }
}