// 引入系统基础库
using System;
// 引入泛型集合库（包含 List<T> 等）
using System.Collections.Generic;
// 引入串口通信库
using System.IO.Ports;
// 引入多线程库（包含 Thread 类，用于创建后台接收线程）
using System.Threading;

// 命名空间，相当于文件夹
namespace EcuTool
{
    // 定义一个接口（Interface），相当于 C 语言里的“纯虚类”。
    // 作用：制定标准。不管你是用串口模拟的 CAN，还是真正的 USB-CAN 设备，只要实现这个接口，上层代码就能通用。
    public interface ICanChannel
    {
        // 打开通道。baudIndex 是波特率索引（这里没用上，但预留了）
        bool Open(int baudIndex);
        // 关闭通道
        void Close();
        // 发送一帧 CAN 数据（参数：ID，数据字节数组）
        void Send(int id, byte[] data);
        // 定义一个事件：当收到一帧 CAN 数据时触发（参数：ID，数据字节数组）
        event Action<int, byte[]>? FrameReceived;
    }

    // 定义一个实现类 CanChannel，继承并实现上面的 ICanChannel 接口
    public class CanChannel : ICanChannel
    {
        // 属性：串口名称。默认值为 "COM5"（对应你的 USB 转串口设备）
        public string PortName { get; set; } = "COM5";

        // 定义常量：波特率。2M 波特率在车载 CAN 设备中很常见，因为要传大量数据
        private const int BAUD = 2000000;

        // 串口对象。? 表示它可能为空
        private SerialPort? _sp;
        // 定义一个后台接收线程
        private Thread? _rxThread;
        // 定义一个标志位：是否正在运行。volatile 保证多线程之间能立刻看到它的修改
        private volatile bool _running;

        // 定义一个锁对象，用于保护“发送”操作，防止多个线程同时往串口写数据导致冲突
        private readonly object _sendLock = new();
        // 定义一个接收缓冲区（List 动态数组），初始化容量 4096 字节
        private readonly List<byte> _rxBuf = new(4096);

        // 声明事件（由接口规定）
        public event Action<int, byte[]>? FrameReceived;

        // 实现打开通道的方法
        public bool Open(int baudIndex)
        {
            try
            {
                // 实例化串口对象
                _sp = new SerialPort(PortName, BAUD, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 500,
                    WriteTimeout = 500,
                };
                // 打开物理串口
                _sp.Open();

                // 组装一包“配置命令”（告诉 USB-CAN 模块：我要开始通信了，请设置好参数）
                // 0xAA 0x55 是帧头，0x02 是配置命令，后面是一堆配置参数
                byte[] cfg = { 0xAA, 0x55, 0x02, 0x03, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                // 计算校验和
                byte sum = 0;
                // 从第 2 个字节加到第 18 个字节
                for (int i = 2; i < 19; i++) sum = (byte)(sum + cfg[i]);
                // 把算好的校验和放在第 19 个字节（最后一字节）
                cfg[19] = sum;
                // 通过串口把这 20 个字节的配置命令发出去
                _sp.Write(cfg, 0, 20);

                // 标记为“正在运行”
                _running = true;
                // 创建后台接收线程。IsBackground = true 表示主窗口一关，这个线程跟着死掉
                _rxThread = new Thread(RxLoop) { IsBackground = true, Name = "CanRx" };
                // 启动接收线程
                _rxThread.Start();
                // 返回成功
                return true;
            }
            catch
            {
                // 如果出错了，关掉串口，置空，返回失败
                try { _sp?.Close(); } catch { }
                _sp = null;
                return false;
            }
        }

        // 实现关闭通道的方法
        public void Close()
        {
            // 把运行标志改为 false，接收线程的死循环就会退出
            _running = false;
            // 等待接收线程结束（最多等 300 毫秒，防止界面卡死）
            try { _rxThread?.Join(300); } catch { }
            // 关闭串口并释放
            try { _sp?.Close(); } catch { }
            _sp = null;
        }

        // 实现发送 CAN 数据的方法
        public void Send(int id, byte[] data)
        {
            var sp = _sp;
            // 防呆：串口没开直接退出
            if (sp == null || !sp.IsOpen) return;

            // 准备一个 20 字节的数组，用来装这包 CAN 数据
            var f = new byte[20];
            // 填入帧头（AA 55）、数据帧命令（01）、帧类型等固定字节
            f[0] = 0xAA; f[1] = 0x55; f[2] = 0x01; f[3] = 0x01; f[4] = 0x01;
            // 填入 CAN ID（低字节）
            f[5] = (byte)(id & 0xFF);
            // 填入 CAN ID（高字节）
            f[6] = (byte)((id >> 8) & 0xFF);
            // 计算数据长度（最多 8 个字节）
            int len = Math.Min(data.Length, 8);
            // 填入数据长度
            f[9] = (byte)len;
            // 填入真正的 8 字节数据（如果不够 8 个字节，剩下补 0）
            for (int i = 0; i < 8; i++) f[10 + i] = i < len ? data[i] : (byte)0x00;

            // 计算这包数据的校验和
            byte sum = 0;
            for (int i = 2; i < 19; i++) sum = (byte)(sum + f[i]);
            // 放入校验和
            f[19] = sum;

            // 加锁后写入串口，防止多线程同时发导致数据粘连
            lock (_sendLock) { sp.Write(f, 0, 20); }
        }

        // 后台接收线程的死循环
        private void RxLoop()
        {
            // 准备一个临时缓冲区
            var tmp = new byte[256];
            // 只要 _running 是 true，就一直循环
            while (_running)
            {
                int n;
                // 从串口读取数据，存进 tmp 数组，返回实际读到的字节数 n
                try { n = _sp!.Read(tmp, 0, tmp.Length); }
                catch (TimeoutException) { continue; } // 如果超时了没数据，继续循环等
                catch { break; } // 如果是硬件错误，跳出循环
                if (n <= 0) continue; // 读到了 0 个字节，继续等

                // 加锁保护接收缓冲区，防止主线程和接收线程同时操作导致崩溃
                lock (_rxBuf)
                {
                    // 把刚才读到的字节全部追加到接收缓冲区（_rxBuf）尾部
                    for (int i = 0; i < n; i++) _rxBuf.Add(tmp[i]);

                    // 只要缓冲区里的数据够 20 字节，就尝试解析一帧
                    while (_rxBuf.Count >= 20)
                    {
                        // 检查帧头：是不是 AA 55 01（01 表示数据帧）
                        if (_rxBuf[0] == 0xAA && _rxBuf[1] == 0x55 && _rxBuf[2] == 0x01)
                        {
                            // 计算校验和
                            byte sum = 0;
                            for (int k = 2; k < 19; k++) sum = (byte)(sum + _rxBuf[k]);
                            // 如果校验和一致，说明数据没问题
                            if (_rxBuf[19] == sum)
                            {
                                // 提取 CAN ID（低字节 + 高字节）
                                int id = _rxBuf[5] | (_rxBuf[6] << 8);
                                // 提取 8 字节数据
                                var d = new byte[8];
                                _rxBuf.CopyTo(10, d, 0, 8);
                                // 把这 20 个字节从缓冲区里删掉（因为已经处理完了）
                                _rxBuf.RemoveRange(0, 20);
                                // 触发事件，通知订阅者（比如主界面）“收到一帧 CAN 数据”
                                FrameReceived?.Invoke(id, d);
                                continue; // 继续检查有没有下一帧
                            }
                        }
                        // 如果帧头不对或者校验和错，说明遇到脏数据，把第一个字节丢掉，重新找帧头
                        _rxBuf.RemoveAt(0);
                    }
                }
            }
        }
    }
}