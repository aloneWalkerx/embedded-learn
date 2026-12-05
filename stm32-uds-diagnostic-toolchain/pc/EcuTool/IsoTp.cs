// 引入系统基础库
using System;
// 引入集合库（List 等）
using System.Collections.Generic;
// 引入诊断库（提供 Stopwatch 秒表，用于精确计时）
using System.Diagnostics;
// 引入多线程库（提供 Thread、ManualResetEventSlim 等）
using System.Threading;

// 命名空间
namespace EcuTool
{
    /// <summary>
    /// ISO 15765-2 传输层（PC 侧 = Tester）。
    ///
    /// 发送：≤7 字节直接单帧；更长先发 FF，等 ECU 回 FC，再按 STmin 发 CF。
    /// 接收：收到 FF 立刻回 FC（30 00 00），然后按序号拼接 CF，收满就通知。
    ///
    /// 与 ECU 侧的 isotp.c 是对称的两半。
    /// </summary>
    public class IsoTp
    {
        // 保存底层的 CAN 通道对象（用于发消息）
        private readonly ICanChannel _can;
        // 请求 ID（默认 0x7E0，PC发给ECU的ID）
        private readonly int _txId;
        // 响应 ID（默认 0x7E8，ECU回给PC的ID）
        private readonly int _rxId;

        // 定义一个锁对象。因为接收线程和发送线程可能同时操作数据，必须加锁保护
        private readonly object _lock = new();
        // 接收缓冲区（相当于 C 语言的 byte 数组）
        private readonly List<byte> _rxBuf = new();
        // 本包总长；-1 表示当前没在收多帧
        private int _rxTotal = -1;
        // 下一个期望的连续帧序号（1~15，0 回绕）
        private int _rxNextSn;
        // 标志位：整包是否已经收齐了
        private bool _rxDone;
        // 发送时的标志位：ECU 回的流控帧（FC）是否到了。volatile 保证多线程立刻可见
        private volatile bool _fcReceived;
        // 等响应用的“信号灯”（门闩）。相当于 C 语言的信号量
        private ManualResetEventSlim? _evt;
        // 12 位长度上限（4095）
        public const int MaxLen = 4095;
        // 两个连续帧（CF）之间的最小间隔时间（5ms）
        public int StminMs { get; set; } = 5;

        // 构造函数
        public IsoTp(ICanChannel can, int txId = 0x7E0, int rxId = 0x7E8)
        {
            _can = can;
            _txId = txId;
            _rxId = rxId;
            // 订阅底层的接收事件：以后只要底层 CAN 通道收到 0x7E8 的帧，就自动跳转到 OnFrame 函数处理
            _can.FrameReceived += OnFrame;
        }

        /// <summary>总线收到一帧时被调用（在 CanChannel 的收线程上）。</summary>
        // 注意：这个函数运行在后台的接收线程里，绝对不能操作 UI 控件！
        private void OnFrame(int id, byte[] d)
        {
            // 如果收到的 ID 不是我们要的（0x7E8），或者数据长度小于1，直接忽略
            if (id != _rxId || d.Length < 1) return;
            // 提取首字节的高 4 位（PCI），判断帧类型
            int pci = d[0] & 0xF0;

            // 根据帧类型分派处理
            switch (pci)
            {
                // 单帧 SF
                case 0x00:
                    {
                        // 低 4 位是数据长度
                        int n = d[0] & 0x0F;
                        if (n == 0 || n > 7) return;

                        // 上锁，防止其他地方正在读 _rxBuf
                        lock (_lock)
                        {
                            _rxBuf.Clear();
                            for (int i = 0; i < n; i++) _rxBuf.Add(d[1 + i]);
                            _rxTotal = n;
                            _rxDone = true;
                        }
                        // 叫醒正在 WaitResponse 等待的线程（发信号，门闩打开）
                        _evt?.Set();
                        break;
                    }

                // 首帧 FF
                case 0x10:
                    {
                        // 拼出 12 位总长度
                        int total = ((d[0] & 0x0F) << 8) | d[1];
                        if (total <= 7 || total > MaxLen) return;

                        lock (_lock)
                        {
                            _rxBuf.Clear();
                            // FF 帧带 6 字节数据
                            for (int i = 2; i < d.Length; i++) _rxBuf.Add(d[i]);
                            _rxTotal = total;
                            // 下一个 CF 序号是 1
                            _rxNextSn = 1;
                            _rxDone = false;
                        }

                        // 【重点】收到首帧，立刻回一帧流控（FC）给 ECU。
                        // 30 = 继续发(CTS)，00 = BS不限块，00 = STmin 0ms
                        _can.Send(_txId, new byte[] { 0x30, 0x00, 0x00, 0, 0, 0, 0, 0 });
                        break;
                    }
                // 连续帧 CF
                case 0x20:
                    {
                        bool done;
                        lock (_lock)
                        {
                            // 如果没在接收状态（_rxTotal < 0），直接忽略
                            if (_rxTotal < 0) return;

                            int sn = d[0] & 0x0F;
                            // 序号不匹配：说明丢帧了，整包作废
                            if (sn != _rxNextSn)
                            {
                                _rxTotal = -1;
                                return;
                            }

                            // 把数据拷贝进缓冲区（直到收满 _rxTotal 为止）
                            for (int i = 1; i < d.Length && _rxBuf.Count < _rxTotal; i++)
                                _rxBuf.Add(d[i]);
                            // 序号加一，0~15 循环
                            _rxNextSn = (_rxNextSn + 1) & 0x0F;

                            if (_rxBuf.Count >= _rxTotal) _rxDone = true;
                            done = _rxDone;
                        }
                        // 如果收满了，叫醒等待的线程
                        if (done) _evt?.Set();
                        break;
                    }
                // 流控帧 FC（发送长数据时，ECU回给我们的）
                case 0x30:
                    _fcReceived = true;  // 把标志位置为 true，SendTp 里的死循环就会检测到并跳出
                    break;
            }
        }

        /// <summary>只等响应，不发请求（0x78 之后等终响应时用）。超时返回 null。</summary>
        public byte[]? WaitResponse(int timeoutMs = 2000)
        {
            // 实例化一个信号灯（初始状态是关门）
            _evt = new ManualResetEventSlim(false);
            // 清空之前的状态
            lock (_lock) { _rxBuf.Clear(); _rxTotal = -1; _rxDone = false; }

            // 死等信号灯。如果超时（比如2秒内没收到），返回 null
            if (!_evt.Wait(timeoutMs)) return null;
            // 收到信号了，加锁把缓冲区里的数据拷出来返回
            lock (_lock) return _rxBuf.ToArray();
        }

        /// <summary>发一包并等完整响应。超时返回 null。</summary>
        public byte[]? SendThenReceive(byte[] req, int timeoutMs = 2000)
        {
            // 实例化信号灯
            _evt = new ManualResetEventSlim(false);
            // 清空接收状态
            lock (_lock) { _rxBuf.Clear(); _rxTotal = -1; _rxDone = false; }

            // 先把请求发出去（内部会自动处理单帧还是多帧）
            SendTp(req);

            // 然后等待对方回响应，最多等 timeoutMs 毫秒
            if (!_evt.Wait(timeoutMs)) return null;
            lock (_lock) return _rxBuf.ToArray();
        }

        /// <summary>把一包数据按 ISO-TP 发出去（≤7 单帧；更长 FF + 等 FC + CF）。</summary>
        private void SendTp(byte[] buf)
        {
            // ── 单帧：PCI = 长度 ──
            if (buf.Length <= 7)
            {
                var f = new byte[8];
                // 首字节填长度（高4位默认是0，表示单帧）
                f[0] = (byte)buf.Length;
                // 从第1个字节开始，把数据拷进去
                Array.Copy(buf, 0, f, 1, buf.Length);
                // 剩余的空位填 0xCC（填充字节）
                for (int i = buf.Length + 1; i < 8; i++) f[i] = 0xCC;
                // 发送
                _can.Send(_txId, f);
                return;
            }

            // ── 首帧：PCI = 0x1 + 长度高 4 位，第二字节 = 长度低 8 位 ──
            var ff = new byte[8];
            ff[0] = (byte)(0x10 | ((buf.Length >> 8) & 0x0F));
            ff[1] = (byte)(buf.Length & 0xFF);
            // 首帧只带前 6 字节数据
            Array.Copy(buf, 0, ff, 2, 6);

            // 清空 FC 标志位，准备等 ECU 回流控帧
            _fcReceived = false;
            // 发送首帧
            _can.Send(_txId, ff);

            // 等 ECU 的流控帧（最多等 200ms）
            var sw = Stopwatch.StartNew();
            while (!_fcReceived && sw.ElapsedMilliseconds < 200)
                Thread.Sleep(1); // 睡 1 毫秒，别把 CPU 占满

            // 如果 200ms 到了还没收到 FC，说明 ECU 没准备好，直接抛异常
            if (!_fcReceived) throw new TimeoutException("等 ECU 流控帧超时");

            // ── 连续帧：每帧 7 字节，序号 1,2,...，按 STmin 间隔 ──
            int off = 6, sn = 1; // 偏移量从 6 开始（因为前面已经发了 6 字节），序号从 1 开始
            while (off < buf.Length)
            {
                var cf = new byte[8];
                // 本帧要发的字节数（最多 7 字节）
                int n = Math.Min(7, buf.Length - off);
                // 首字节：0x20（表示连续帧） | 序号
                cf[0] = (byte)(0x20 | (sn & 0x0F));
                // 拷贝数据
                Array.Copy(buf, off, cf, 1, n);
                // 剩余填 0xCC
                for (int i = n + 1; i < 8; i++) cf[i] = 0xCC;

                // 发送连续帧
                _can.Send(_txId, cf);
                // 偏移量增加
                off += n;
                // 序号加一，0~15 循环
                sn = (sn + 1) & 0x0F;
                // 强制休息几毫秒，满足 STmin 要求
                Thread.Sleep(StminMs);
            }
        }
    }
}