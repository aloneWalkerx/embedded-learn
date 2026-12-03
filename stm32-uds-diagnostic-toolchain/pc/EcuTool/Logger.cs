using System;
using System.Drawing;
using System.Windows.Forms;

namespace EcuTool
{
    // 四个级别：普通信息 / 警告 / 错误 / 成功
    public enum LogLevel { Info, Warn, Error, Ok }

    /// <summary>
    /// 带毫秒时间戳、按级别上色、线程安全的日志。
    /// 后台线程调用时会自动 BeginInvoke 回到 UI 线程。
    /// </summary>
    public class Logger
    {
        private readonly RichTextBox _box;
        private const int MaxLines = 5000;     // 超过就清空，防内存无限涨

        public Logger(RichTextBox box) => _box = box;

        public void Info(string msg) => Write(LogLevel.Info, msg);
        public void Warn(string msg) => Write(LogLevel.Warn, msg);
        public void Error(string msg) => Write(LogLevel.Error, msg);
        public void Ok(string msg) => Write(LogLevel.Ok, msg);

        public void Write(LogLevel level, string msg)
        {
            // 级别 → 4 个字符的标签，方便对齐
            string tag = level switch
            {
                LogLevel.Warn => "WARN",
                LogLevel.Error => "ERR ",
                LogLevel.Ok => "OK  ",
                _ => "INFO",
            };

            // HH:mm:ss.fff：排查超时要看帧间隔，秒级不够用
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] {tag} {msg}";

            try
            {
                // InvokeRequired = 我现在不在 UI 线程
                if (_box.InvokeRequired)
                {
                    _box.BeginInvoke(new Action(() => Append(level, line)));
                    return;
                }
                Append(level, line);
            }
            catch (Exception)
            {
                // 窗口正在关闭、句柄已销毁时 BeginInvoke 会抛，忽略
            }
        }

        private void Append(LogLevel level, string line)
        {
            if (_box.IsDisposed) return;

            _box.SelectionStart = _box.TextLength;
            _box.SelectionLength = 0;
            _box.SelectionColor = level switch
            {
                LogLevel.Warn => Color.DarkOrange,
                LogLevel.Error => Color.IndianRed,
                LogLevel.Ok => Color.SeaGreen,
                _ => Color.SteelBlue,
            };

            _box.AppendText(line + Environment.NewLine);
            _box.SelectionColor = _box.ForeColor;   // 恢复默认色
            _box.ScrollToCaret();

            if (_box.Lines.Length > MaxLines) _box.Clear();
        }
    }
}