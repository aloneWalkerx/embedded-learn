// 引入系统基础库（提供异常处理、DateTime 时间、AppDomain 等）
using System;
// 引入文件读写库（用于把崩溃日志写入硬盘文件）
using System.IO;
// 引入 Windows 窗口库（提供 Application 和 MessageBox）
using System.Windows.Forms;

// 命名空间：相当于项目的文件夹名
namespace EcuTool
{
    // internal 表示这个类只在本项目内可用，static 表示这是一个静态类，不需要 new 就能直接调用
    internal static class Program
    {
        // [STAThread] 是 C# 桌面程序的强制要求。
        // 意思是：主线程必须是“单线程套间”模式（Single-Threaded Apartment）。
        // 因为 Windows 的剪贴板、文件对话框等组件必须在 STA 模式下才能正常工作，不加会直接报错。
        [STAThread]
        static void Main()
        {
            // 初始化应用程序的全局配置（比如高 DPI 适配、默认字体等），这是 .NET 6 之后的推荐写法
            ApplicationConfiguration.Initialize();

            // ── 兜底网 1：UI 线程里没被 try/catch 接住的异常 ──
            // 告诉系统：如果主界面线程里抛出了没人管的异常，不要直接杀掉进程，而是交给我处理。
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            // 注册事件：一旦 UI 线程发生未捕获异常，就自动执行 ReportCrash 函数去写日志
            Application.ThreadException += (s, e) => ReportCrash(e.Exception);

            // ── 兜底网 2：后台线程里没接住的异常 ──
            // 注册事件：如果后台线程（比如串口接收线程）发生未捕获异常，也自动去执行 ReportCrash
            AppDomain.CurrentDomain.UnhandledException +=
                (s, e) => ReportCrash(e.ExceptionObject as Exception);

            // 正式启动程序！创建并显示 MainForm 窗口，进入事件循环（死循环，直到窗口被关闭）
            Application.Run(new MainForm());
        }

        /// <summary>把异常写到 logs\crash.log，并弹框；程序不闪退。</summary>
        // 专门处理崩溃的函数（接收一个 Exception 异常对象）
        private static void ReportCrash(Exception? ex)
        {
            // 把异常对象转成完整的文字描述（包含了错误信息、调用堆栈等），如果为空就写 "(未知异常)"
            string text = ex?.ToString() ?? "(未知异常)";

            try
            {
                // 获取程序当前所在目录，并在后面拼上 "logs" 文件夹名
                string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
                // 如果 logs 文件夹不存在，就创建它
                Directory.CreateDirectory(dir);
                // 以“追加”的方式，把崩溃时间和错误详情写入 crash.log 文件
                File.AppendAllText(Path.Combine(dir, "crash.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}]{Environment.NewLine}" +
                    $"{text}{Environment.NewLine}{Environment.NewLine}");
            }
            // 如果连写文件都失败了（比如硬盘满了、没权限），就忽略，绝不能因为写日志失败又引发新的崩溃
            catch { }

            // 弹出一个 MessageBox 错误提示框，告诉用户程序出了什么错，并提示日志已经保存到哪了
            MessageBox.Show(text, "程序出错（已写入 logs\\crash.log）",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}