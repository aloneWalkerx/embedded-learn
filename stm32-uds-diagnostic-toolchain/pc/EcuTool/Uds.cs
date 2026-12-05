// 引入系统基础库（提供 Exception、BitConverter、Array 等基础类）
using System;
// 引入文本编码库（用于把字节数组转成字符串，比如把 VIN 码的字节转成英文字母）
using System.Text;

// 命名空间，相当于文件夹，防止类名冲突
namespace EcuTool
{
    /// <summary>
    /// ISO 14229 UDS 客户端（PC 侧 = Tester）。
    /// 
    /// 关键点：收到 `7F xx 78` 不是失败，是"还在处理"——必须继续等终响应。
    /// 其余负响应（7F xx 非 78）才抛 UdsException。
    /// </summary>
    public class Uds
    {
        // 保存底层的 ISO-TP 对象（相当于邮递员，负责打包和拆包）
        // readonly 表示这个变量只能在构造函数里赋值，之后不能改
        private readonly IsoTp _tp;

        // P2：普通请求的响应超时（ECU 端 50ms，PC 端给足 2 秒）
        // { get; set; } 是 C# 的属性写法，相当于 C 语言里提供了 get_P2Ms() 和 set_P2Ms() 函数
        public int P2Ms { get; set; } = 2000;

        // P2*：收到 0x78 之后的等待时间（擦除 Flash 要 8~15 秒，所以给 15 秒）
        public int P2StarMs { get; set; } = 30000;

        // 0x34 应答里的 maxNumberOfBlockLength - 2（表示每次传输的最大数据量）
        // { get; private set; } 表示外部只能读，不能改（由程序内部根据 ECU 的回复自动计算）
        public int MaxBlockData { get; private set; } = 512;

        // 构造函数：创建 UDS 对象时，传入底层的 ISO-TP 对象
        // 可选日志回调：收到 0x78 时通知界面（D17 用来看"挂起"过程）
        public Action<string>? Log { get; set; }

        public Uds(IsoTp tp) { _tp = tp; }

        // ============================================================
        // 底层：发请求 + 处理 0x78 + 处理负响应
        // ============================================================

        // 所有诊断服务（读数据、写数据、刷写等）最终都会调用这个 Request 方法
        public byte[] Request(byte[] req)
        {
            // 通过 ISO-TP 发送请求，并等待响应（默认等 2 秒，P2Ms）
            var resp = _tp.SendThenReceive(req, P2Ms);

            // 如果等了 2 秒没回复，直接抛超时异常
            if (resp == null)
                throw new TimeoutException("P2 超时：" + BitConverter.ToString(req));

            // ── 0x78 挂起：ECU 说“还在干”，继续等，不算失败 ──
            // guard 用来防止 ECU 一直回 0x78 导致死循环
            int guard = 0;
            // 判断条件：回复长度≥3 且 首字节是 0x7F（否定响应） 且 第3字节是 0x78（挂起）
            while (resp.Length >= 3 && resp[0] == 0x7F && resp[2] == 0x78)
            {
                // 如果 ECU 挂了 10 次 0x78 还没干完，说明它卡死了，直接超时
                if (++guard > 10)
                    throw new TimeoutException("0x78 挂起次数过多");

                // 通知界面“正在挂起等待”（是等待，不是失败）
                Log?.Invoke($"收到 0x78（服务 0x{resp[1]:X2} 挂起），继续等终响应，最长 {P2StarMs} ms…");

                // 继续等，这次给的时间是 P2*（15秒），因为擦 Flash 确实很慢
                resp = _tp.WaitResponse(P2StarMs);
                if (resp == null)
                    throw new TimeoutException("0x78 之后终响应超时");
            }

            // ── 其他负响应：抛异常，带上 NRC ──
            // 如果首字节是 0x7F（否定响应），且不是 0x78 挂起，说明 ECU 真的拒绝了
            if (resp.Length >= 3 && resp[0] == 0x7F)
                // 抛出自定义的 UdsException 异常，把 SID 和 NRC 传进去
                throw new UdsException(resp[1], resp[2]);

            // 正常情况，返回 ECU 的肯定响应数据
            return resp;
        }

        // ============================================================
        // 服务封装（给上层 UI 用的快捷按钮）
        // ============================================================

        // 0x10 切换会话（比如切到扩展会话 0x03）
        public void SetSession(byte sess)
        {
            // Request 内部会自动处理 0x78 和负响应，Check 校验首字节是不是 0x50
            Check(Request(new byte[] { 0x10, sess }), 0x50);
        }

        // 0x11 复位 ECU
        public void EcuReset()
        {
            // 发 11 01（硬复位），校验回复首字节是不是 0x51
            Check(Request(new byte[] { 0x11, 0x01 }), 0x51);
        }

        // 0x3E 心跳保持（发完直接忽略回复，不关心成不成功）
        public void TesterPresent()
        {
            // try-catch 包起来，不管成不成功都不报错，免得刷新时卡住程序
            try { Request(new byte[] { 0x3E, 0x00 }); } catch { }
        }

        // 0x22 读数据（传入 16 位的 DID，返回数据部分）
        public byte[] ReadDid(ushort did)
        {
            // 拼装请求：22 + DID 高字节 + DID 低字节
            var r = Request(new byte[] { 0x22, (byte)(did >> 8), (byte)did });
            // 校验首字节是不是 0x62（正响应 SID = 0x22 + 0x40）
            Check(r, 0x62);

            // 62 + DID(2 字节) + 数据
            // 创建返回的数据数组，长度 = 总长度 - 3（去掉 62 和 2 字节 DID）
            var d = new byte[r.Length - 3];
            // 从原数组中拷贝真实数据（从索引 3 开始拷）
            Array.Copy(r, 3, d, 0, d.Length);
            return d;
        }

        // 读 VIN 码（内部其实就是读 0xF190 这个 DID，然后转成字符串，并去掉首尾的空字符）
        // => 是表达式体写法，相当于 { return ...; }
        public string ReadVin() => Encoding.ASCII.GetString(ReadDid(0xF190)).Trim('\0', ' ');

        // 0x2E 写数据
        public void WriteDid(ushort did, byte[] data)
        {
            // 拼装请求数组：2E + DID(2字节) + 数据
            var req = new byte[3 + data.Length];
            req[0] = 0x2E;
            req[1] = (byte)(did >> 8);
            req[2] = (byte)did;
            // 把数据拷到第 3 个字节之后的位置
            Array.Copy(data, 0, req, 3, data.Length);
            // 发送并校验首字节是不是 0x6E（0x2E + 0x40）
            Check(Request(req), 0x6E);
        }

        /// <summary>种子-密钥解锁；算法必须和 ECU 的 calc_key 一致。</summary>
        public void Unlock(byte level = 0x01)
        {
            // 第一步：发 27 01，请求种子
            var seedResp = Request(new byte[] { 0x27, level });
            // 校验首字节是不是 0x67（0x27 + 0x40）
            Check(seedResp, 0x67);
            // 正常回复长度至少 6 字节（67 + 01 + 4字节种子）
            if (seedResp.Length < 6) throw new UdsException(0x27, 0x13);

            // 4 字节种子按大端拼（高位在前）
            uint seed = ((uint)seedResp[2] << 24) | ((uint)seedResp[3] << 16) |
                        ((uint)seedResp[4] << 8) | (uint)seedResp[5];

            // 全 0 = 已经解锁（ECU 如果已解锁，会回 4 个 0 表示无需再解）
            if (seed == 0) return;

            // 第二步：根据算法计算密钥
            uint key = CalcKey(seed);
            // 发送 27 02 + 4字节密钥，并校验回复首字节是不是 0x67
            Check(Request(new byte[]
            {
                0x27, (byte)(level + 1),
                (byte)(key >> 24), (byte)(key >> 16), (byte)(key >> 8), (byte)key
            }), 0x67);
        }

        /// <summary>和 ECU 的 calc_key 完全一致：异或 → 循环左移 3 → 加常量。</summary>
        public static uint CalcKey(uint seed)
        {
            uint k = seed ^ 0xA5A5A5A5u; // 第一步：异或常量
            k = (k << 3) | (k >> 29);    // 第二步：循环左移 3 位
            k += 0x1A2B3C4Du;            // 第三步：加常量
            return k;
        }

        // 0x31 例程控制
        public byte[] Routine(ushort rid, byte[]? param = null)
        {
            // 长度 = 固定4字节 + 参数长度
            // ?? 是空合并运算符：如果 param 为 null，就取 0
            int n = 4 + (param?.Length ?? 0);
            var req = new byte[n];
            req[0] = 0x31;
            // 子功能：0x01 表示启动例程
            req[1] = 0x01;
            req[2] = (byte)(rid >> 8);
            req[3] = (byte)rid;
            // 如果有参数，就拷到数组后面
            if (param != null) Array.Copy(param, 0, req, 4, param.Length);

            var r = Request(req);
            // 校验首字节是不是 0x71（0x31 + 0x40）
            Check(r, 0x71);
            return r;
        }

        // 0x34 请求下载（刷写前奏）
        public void RequestDownload(uint addr, uint size)
        {
            // 构造 11 字节请求
            var req = new byte[11];
            req[0] = 0x34;
            // 数据格式：不压缩、不加密
            req[1] = 0x00;
            // ALFID：高4位=长度字节数，低4位=地址字节数。0x44 表示地址和长度都是 4 字节
            req[2] = 0x44;
            // 填入 4 字节的起始地址（大端）
            req[3] = (byte)(addr >> 24); req[4] = (byte)(addr >> 16);
            req[5] = (byte)(addr >> 8); req[6] = (byte)addr;
            // 填入 4 字节的固件总大小（大端）
            req[7] = (byte)(size >> 24); req[8] = (byte)(size >> 16);
            req[9] = (byte)(size >> 8); req[10] = (byte)size;

            var r = Request(req);
            // 校验首字节是不是 0x74（0x34 + 0x40）
            Check(r, 0x74);

            // 74 + 长度格式(1) + maxNumberOfBlockLength(N)
            // 解析 ECU 允许的最大传输块大小
            if (r.Length >= 4)
            {
                int lfid = r[1] & 0x0F; // 低4位是长度字节数
                int mb = 0;
                // 根据长度字节数，拼出 maxNumberOfBlockLength
                for (int i = 0; i < lfid; i++) mb = (mb << 8) | r[2 + i];
                // 去掉 2 字节（SID 和序号），剩下的就是真正能传的数据量
                MaxBlockData = mb > 2 ? mb - 2 : 512;
            }
        }

        // 0x36 传输数据（一块一块传）
        public void TransferData(byte counter, byte[] data)
        {
            var req = new byte[2 + data.Length];
            req[0] = 0x36;
            req[1] = counter; // 块序号（0~255 循环）
            Array.Copy(data, 0, req, 2, data.Length);

            var r = Request(req);
            // 校验首字节是不是 0x76（0x36 + 0x40）
            Check(r, 0x76);
            // 如果 ECU 回复的块序号和我们发的不一样，说明丢包了
            if (r.Length >= 2 && r[1] != counter)
                throw new UdsException(0x36, 0x73);
        }

        // 0x37 退出传输（刷写结束）
        public void RequestTransferExit()
        {
            // 校验首字节是不是 0x77（0x37 + 0x40）
            Check(Request(new byte[] { 0x37 }), 0x77);
        }

        // 内部工具函数：检查 ECU 的响应首字节是不是我们期望的
        private static void Check(byte[] r, byte sid)
        {
            if (r == null || r.Length < 1 || r[0] != sid)
                throw new Exception($"响应异常，期望 0x{sid:X2}，实际 {(r == null ? "null" : BitConverter.ToString(r))}");
        }
    }

    /// <summary>负响应异常：带 SID 和 NRC，消息里直接给出中文含义。</summary>
    // 自定义异常类，继承自系统的 Exception 类
    public class UdsException : Exception
    {
        // 只读属性：被拒绝的服务 ID
        public byte Sid { get; }
        // 只读属性：否定响应码（NRC）
        public byte Nrc { get; }

        // 构造函数：接收 SID 和 NRC
        public UdsException(byte sid, byte nrc)
            // base(...) 相当于把错误信息传给父类 Exception，这样在弹窗时就能直接显示这行中文
            : base($"负响应：服务 0x{sid:X2} 被拒，NRC = 0x{nrc:X2}（{NrcText(nrc)}）")
        {
            Sid = sid;
            Nrc = nrc;
        }

        // C# 8.0 的新语法：switch 表达式。相当于 C 语言的 switch-case，但是把返回值直接写在里面，非常简洁
        public static string NrcText(byte nrc) => nrc switch
        {
            0x11 => "服务不支持",
            0x12 => "子功能不支持",
            0x13 => "长度错误",
            0x22 => "条件不满足（会话/解锁）",
            0x24 => "请求序列错误",
            0x31 => "请求超出范围",
            0x33 => "安全访问被拒",
            0x35 => "密钥无效",
            0x36 => "尝试次数超限",
            0x72 => "通用编程失败",
            0x73 => "块序号错误",
            0x78 => "响应挂起",
            _ => "未知" // _ 相当于 default
        };
    }
}