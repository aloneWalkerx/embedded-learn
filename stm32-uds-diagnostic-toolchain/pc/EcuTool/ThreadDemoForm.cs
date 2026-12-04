// 引入系统基础库
using System;
// 引入诊断库（提供 Stopwatch 秒表类，用于精确计时）
using System.Diagnostics;
// 引入绘图库（Point, Size, Color 等）
using System.Drawing;
// 引入多线程库（提供 Thread 类）
using System.Threading;
// 引入窗口库
using System.Windows.Forms;

// 命名空间
namespace EcuTool
{
    // 定义一个窗体类，用于演示线程
    public class ThreadDemoForm : Form
    {
        // 定义同步 Invoke 按钮
        private Button btnSync = null!;
        // 定义异步 BeginInvoke 按钮
        private Button btnAsync = null!;
        // 定义结果标签
        private Label lblResult = null!;
        // 定义日志显示框
        private RichTextBox log = null!;

        // 常量：循环次数 100 次
        private const int TIMES = 100;
        // 常量：模拟 UI 线程每次干活的耗时 5 毫秒
        private const int UI_WORK_MS = 5;

        // 构造函数
        public ThreadDemoForm()
        {
            // 设置窗口标题
            Text = " 线程演示：Invoke vs BeginInvoke";
            // 设置窗口大小
            ClientSize = new Size(720, 420);
            // 设置居中
            StartPosition = FormStartPosition.CenterParent;
            // 画界面
            BuildUi();
        }

        // 画界面的函数
        private void BuildUi()
        {
            // 创建同步按钮
            btnSync = new Button
            {
                Text = "同步 Invoke ×100",
                Location = new Point(10, 10),
                Size = new Size(150, 32),
            };

            // 创建异步按钮
            btnAsync = new Button
            {
                Text = "异步 BeginInvoke ×100",
                Location = new Point(170, 10),
                Size = new Size(170, 32),
            };

            // 创建结果标签
            lblResult = new Label
            {
                Text = "点上面两个按钮对比",
                Location = new Point(10, 52),
                AutoSize = true,
            };

            // 创建日志框
            log = new RichTextBox
            {
                Location = new Point(10, 80),
                Size = new Size(700, 325),
                ReadOnly = true,
                BackColor = Color.White,
                Font = new Font("Consolas", 9F),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom
                       | AnchorStyles.Left | AnchorStyles.Right,
            };

            // 把控件加进窗体
            Controls.AddRange(new Control[] { btnSync, btnAsync, lblResult, log });

            // 绑定点击事件，传入 sync: true 或 false
            btnSync.Click += (s, e) => RunDemo(sync: true);
            btnAsync.Click += (s, e) => RunDemo(sync: false);
        }

        // 真正跑演示逻辑的函数
        private void RunDemo(bool sync)
        {
            // 运行期间，把两个按钮都禁用，防止重复点击
            btnSync.Enabled = false;
            btnAsync.Enabled = false;
            // 清空上一次的日志
            log.Clear();
            // 提示运行中
            lblResult.Text = "运行中……（试试拖一下窗口）";

            // 启动一个高精度的秒表，开始计时
            var sw = Stopwatch.StartNew();
            // 记录“投递完 100 次任务”消耗的时间，初始为 -1
            long postMs = -1;
            // 记录 UI 线程实际完成的任务数量
            int done = 0;

            // 创建一个后台线程（相当于 C 语言的 pthread，或者跑开了一个新的死循环）
            var t = new Thread(() =>
            {
                // 循环 100 次
                for (int i = 0; i < TIMES; i++)
                {
                    // 定义一个要在 UI 线程上执行的动作（委托）
                    Action act = () =>
                    {
                        // 计数器加 1
                        done++;
                        // 强行让当前线程睡眠 5 毫秒（模拟 UI 线程在干费时的活）
                        Thread.Sleep(UI_WORK_MS);
                    };

                    // 【核心戏肉来了！】
                    if (sync)
                        Invoke(act);            // 同步投递：后台线程把活儿扔给前台，然后停在这里，死死等着前台干完。
                    else
                        BeginInvoke(act);       // 异步投递：后台线程把活儿扔给前台的“任务筐”里，转头就走，立刻开始下一次循环。
                }

                // 循环结束后，记录一下“投递完 100 次”总共花的时间（注意此时可能 UI 线程还没干完活）
                postMs = sw.ElapsedMilliseconds;

                // 所有的活儿都干完了（或者投递完了），用异步方式回到 UI 线程去更新结果
                BeginInvoke(new Action(() =>
                {
                    // 停止秒表
                    sw.Stop();
                    // 判断当前是什么模式
                    string mode = sync ? "Invoke（同步）" : "BeginInvoke（异步）";
                    // 拼装结果字符串
                    string line =
                        $"{mode}：投递 {TIMES} 次耗时 {postMs} ms，" +
                        $"全部完成耗时 {sw.ElapsedMilliseconds} ms";

                    // 更新标签文字
                    lblResult.Text = line;
                    // 把结果写进日志
                    log.AppendText(line + Environment.NewLine);
                    log.AppendText($"  每帧 UI 工作 {UI_WORK_MS} ms，" +
                                   $"理论总耗时 ≥ {TIMES * UI_WORK_MS} ms" + Environment.NewLine);
                    // 根据模式输出解释
                    log.AppendText(sync
                        ? "  同步：后台线程被 UI 拖住，一帧一帧等，投递耗时≈总耗时\r\n"
                        : "  异步：投递瞬间结束，UI 在消息循环里慢慢做，界面不卡\r\n");

                    // 恢复按钮可用状态
                    btnSync.Enabled = true;
                    btnAsync.Enabled = true;
                }));
            })
            // 设为后台线程：如果主窗口关了，这个线程也会跟着陪葬，不会让程序变成僵尸进程
            { IsBackground = true, Name = "DemoThread" };

            // 启动这个后台线程
            t.Start();
        }
    }
}