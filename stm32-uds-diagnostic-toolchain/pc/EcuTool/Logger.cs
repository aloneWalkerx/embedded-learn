// 引入系统基础库
using System;
// 引入绘图库（用于设置文字颜色，比如 Color.Red）
using System.Drawing;
// 引入窗口库（包含我们要操作的 RichTextBox 控件）
using System.Windows.Forms;

// 命名空间
namespace EcuTool
{
    // 定义一个枚举（Enum），用来表示日志的四个级别。
    // 相当于 C 语言里的 #define LOG_INFO 0，但 C# 的枚举更安全，限定了只能传这四个值。
    public enum LogLevel { Info, Warn, Error, Ok }

    /// <summary>
    /// 带毫秒时间戳、按级别上色、线程安全的日志。
    /// 后台线程调用时会自动 BeginInvoke 回到 UI 线程。
    /// </summary>
    public class Logger
    {
        // 保存传进来的 RichTextBox 控件。因为日志最终要显示在它上面。
        private readonly RichTextBox _box;
        // 定义一个常量：文本框里最多保留 5000 行。
        // 如果不设上限，跑个几天几夜，内存直接爆掉（OOM），程序卡死。
        private const int MaxLines = 5000;

        // 构造函数：创建 Logger 时，必须把界面上的文本框传进来。
        // => 是表达式体写法，相当于 { _box = box; }
        public Logger(RichTextBox box) => _box = box;

        // 下面四个方法，是给外部调用的快捷入口。
        // 比如你想打印一句普通信息，直接 logger.Info("你好") 就行了，不用传 LogLevel.Info。
        public void Info(string msg) => Write(LogLevel.Info, msg);
        public void Warn(string msg) => Write(LogLevel.Warn, msg);
        public void Error(string msg) => Write(LogLevel.Error, msg);
        public void Ok(string msg) => Write(LogLevel.Ok, msg);

        // 真正干活的函数：写日志。外部不管调上面哪个方法，最终都会汇聚到这里。
        public void Write(LogLevel level, string msg)
        {
            // C# 8.0 的 switch 表达式：根据级别，返回一个 4 个字符的标签。
            // 为什么要 4 个字符？因为要强行对齐！WARN、ERR 、OK  、INFO 长度都是 4，这样后面的文字就能整齐划一，非常美观。
            string tag = level switch
            {
                LogLevel.Warn => "WARN",
                LogLevel.Error => "ERR ",
                LogLevel.Ok => "OK  ",
                _ => "INFO", // _ 相当于 default
            };

            // 拼装最终要显示的字符串。格式：[14:30:05.123] INFO 你的消息
            // HH:mm:ss.fff：精确到毫秒。排查 CAN 通信超时时，秒级时间戳根本不够用，必须看毫秒。
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] {tag} {msg}";

            try
            {
                // 【核心机制】InvokeRequired = 我当前是不是在“非主线程”（后台线程）里？
                // 如果是在串口接收线程、定时器线程里调用的这句代码，它就是 true。
                if (_box.InvokeRequired)
                {
                    // 因为跨线程直接改控件会引发异常，所以必须用 BeginInvoke 把任务打包，扔回主线程去排队执行。
                    // 相当于：后台线程写了个纸条，丢进主线程的“任务筐”，主线程有空了再打开纸条去改界面。
                    _box.BeginInvoke(new Action(() => Append(level, line)));
                    return; // 任务已经丢出去了，后台线程功成身退，直接 return。
                }

                // 如果走到这里，说明当前本来就是主线程（UI 线程），那就不需要跨线程，直接当面改！
                Append(level, line);
            }
            catch (Exception)
            {
                // 如果窗口刚好被用户关掉，句柄已销毁，这时候 BeginInvoke 会报错。这里直接吞掉异常，免得崩溃。
            }
        }

        // 真正往文本框里写字、上色的函数。注意：这个函数只能在 UI 线程里跑！
        private void Append(LogLevel level, string line)
        {
            // 如果文本框已经随着窗口销毁了，就别写了，防止崩溃
            if (_box.IsDisposed) return;

            // 把光标移动到文本框的最末尾
            _box.SelectionStart = _box.TextLength;
            // 取消任何高亮选中状态
            _box.SelectionLength = 0;

            // 根据日志级别，设置接下来的文字颜色。
            // 警告用深橙色，错误用血红色，成功用海绿色，普通信息用钢蓝色。
            _box.SelectionColor = level switch
            {
                LogLevel.Warn => Color.DarkOrange,
                LogLevel.Error => Color.IndianRed,
                LogLevel.Ok => Color.SeaGreen,
                _ => Color.SteelBlue,
            };

            // 把拼好的字追加到文本框里，并换行
            _box.AppendText(line + Environment.NewLine);

            // 写完这行字之后，把颜色改回默认的黑色，免得影响下一次输入
            _box.SelectionColor = _box.ForeColor;

            // 让滚动条自动滚到最底部，保证用户永远看到最新的一条
            _box.ScrollToCaret();

            // 兜底清理：如果发现文本框里的行数超过了 5000 行，就全部清空。
            // 防止程序开个几天几夜，把电脑内存撑爆。
            if (_box.Lines.Length > MaxLines) _box.Clear();
        }
    }
}