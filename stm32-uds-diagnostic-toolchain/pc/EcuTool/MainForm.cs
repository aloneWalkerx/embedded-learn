// 引入系统基础库（相当于 C 语言的 #include <stdio.h>，提供控制台、基础数据类型的支持）
using System;
// 引入绘图库（提供 Point 坐标、Size 尺寸、Color 颜色、Font 字体等工具）
using System.Drawing;
// 引入 Windows 窗口库（提供 Form 窗口、Button 按钮、TextBox 文本框等控件）
using System.Windows.Forms;
// 线程安全队列（收线程入队、UI 线程出队）
using System.Collections.Concurrent;
// 读进程 CPU 占用 / 内存
using System.Diagnostics;

// 定义一个叫 EcuTool 的“命名空间”（相当于把代码装进一个叫 EcuTool 的文件夹，防止跟别人的代码撞车）
namespace EcuTool
{
    // 定义一个叫 MainForm 的类，并指明它继承自系统的 Form 类（也就是一个“窗口”）
    // partial 表示这个类分成了两个文件写（一个是系统自动生成的，一个是你眼前这个），最后拼在一起
    public partial class MainForm : Form
    {
        // 定义一个私有的（private）按钮变量，名字叫 btnConnect（连接按钮）
        // = null! 的意思是：我现在还没给它分配内存，但我保证等会儿一定会分配，编译器你别报错
        private Button btnConnect = null!;
        // 定义一个私有的（private）按钮变量，名字叫 btnDisconnect（断开按钮）
        private Button btnDisconnect = null!;
        // 定义一个私有的（private）按钮变量，名字叫 btnErase（擦除按钮）
        private Button btnErase = null!;
        // 定义一个私有的（private）按钮变量，名字叫 btnFlash（刷写按钮）
        private Button btnFlash = null!;
        // 定义一个私有的（private）进度条变量，名字叫 bar
        private ProgressBar bar = null!;
        // 定义一个私有的（private）富文本框变量，名字叫 log（用来显示日志的滚动框）
        private RichTextBox log = null!;
        // 定义一个私有的（private）标签变量，名字叫 lblStatus（用来显示当前状态的文字）
        private Label lblStatus = null!;
        // 打开“串口助手”窗口的按钮
        private Button btnSerial = null!;
        // CAN 自检按钮 + 日志 + 通道对象
        private Button btnCan = null!;
        private Logger _logger = null!;
        private ICanChannel? _can;

        // 收线程 → 队列 → UI 定时器批量取 ──
        // ConcurrentQueue：多线程同时读写不用自己加锁
        private readonly ConcurrentQueue<(int id, byte[] data)> _q = new();
        // 定义一个 WinForms 定时器。?
        // 加 ? 表示它初始可能为 null，等会儿在构造函数里才会 new 出来。
        // 这个定时器专门用来定时刷新界面的统计数据（比如每秒更新一次帧率）。
        private System.Windows.Forms.Timer? _uiTimer;

        // 定义一个标签（Label），用来显示当前的收发速率（比如显示 "帧: 5000  速率: 1000 帧/秒"）。
        private Label lblRate = null!;

        // 定义一个按钮（Button），通常用来触发“压力测试”（模拟高并发收帧）。
        private Button btnStress = null!;

        // 定义一个按钮（Button），用来打开我们刚才写的那个“Invoke vs BeginInvoke”的线程演示窗口。
        private Button btnThread = null!;

        // 定义一个长整型变量，用来记录从程序启动到现在，总共收到了多少帧数据。
        // 这个数字只增不减。
        private long _frameCount;

        // 定义一个长整型变量，记录“上一次统计时”的帧数。
        // 作用是：比如现在是第 6000 帧，上次统计是第 5000 帧，那差值 1000 就是这 0.5 秒内新收到的帧数。
        private long _lastCount;

        // 定义一个 DateTime 类型的变量，记录“上一次统计的时间点”。
        // 初始值为程序刚启动的那一刻（DateTime.Now）。
        // 结合上面的 _lastCount，就能利用公式：“(当前帧数 - 上次帧数) / (当前时间 - 上次时间) = 帧率（fps）”。
        private DateTime _lastStat = DateTime.Now;
        // CPU 占用统计
        private TimeSpan _lastCpu;
        private DateTime _lastCpuTime = DateTime.Now;

        // 构造函数：当你 new MainForm() 的时候，会自动执行这里的代码
        public MainForm()
        {
            // 调用系统自动生成的代码（用来初始化一些默认设定，暂时不用管它）
            InitializeComponent();
            // 调用你自己写的函数：用来在窗口上“画”出所有的按钮和输入框
            BuildUi();
            // ★ BuildUi 里才创建 log，所以 Logger 必须在这之后挂
            _logger = new Logger(log);
            _logger.Info("主窗口就绪");

            // UI 定时器，每 50ms 批量取一次队列（不要每帧刷界面）
            _uiTimer = new System.Windows.Forms.Timer { Interval = 50 };
            _uiTimer.Tick += (s, e) => DrainQueue();
            _uiTimer.Start();
        }

        // 这是一个“事件处理函数”：当窗口刚加载出来的时候，系统会自动调用它（目前里面是空的）
        private void MainForm_Load(object sender, EventArgs e)
        {
        }

        // 自己写的函数：用来手工画界面
        private void BuildUi()
        {
            // 实例化一个 Button 对象，并赋值给 btnConnect
            // 后面的 { ... } 叫“对象初始化器”，相当于 new 完立刻给它填属性
            btnConnect = new Button
            { // 按钮属性开始
                // 按钮上显示的文字叫 "连接"
                Text = "连接",
                // 按钮在窗口里的位置。Point(横坐标X, 纵坐标Y)，X=10，Y=10
                Location = new Point(10, 10),
                // 按钮的尺寸。Size(宽W, 高H)，宽=90，高=30
                Size = new Size(90, 30),
            }; // 按钮属性结束

            // 实例化第二个按钮 btnDisconnect
            btnDisconnect = new Button
            {
                // 按钮文字叫 "断开"
                Text = "断开",
                // 位置坐标：X=110, Y=10
                Location = new Point(110, 10),
                // 尺寸：宽90，高30
                Size = new Size(90, 30),
            };

            // 实例化第三个按钮 btnErase
            btnErase = new Button
            {
                // 按钮文字叫 "擦除"
                Text = "擦除",
                // 位置坐标：X=210, Y=10
                Location = new Point(210, 10),
                // 尺寸：宽90，高30
                Size = new Size(90, 30),
            };

            // 实例化第四个按钮 btnFlash
            btnFlash = new Button
            {
                // 按钮文字叫 "刷写"
                Text = "刷写",
                // 位置坐标：X=310, Y=10
                Location = new Point(310, 10),
                // 尺寸：宽90，高30
                Size = new Size(90, 30),
            };

            // 第 5 个按钮 —— 打开串口助手窗口
            btnSerial = new Button
            {
                Text = "串口助手",
                // 接在“刷写”右边：X=410, Y=10
                Location = new Point(410, 10),
                // 尺寸：宽 90，高 30（和前面 4 个一样）
                Size = new Size(90, 30),
            };

            //：第 6 个按钮 —— CAN 自检（打开 COM13、发 3E 00、看有没有回 7E 00）
            btnCan = new Button
            {
                Text = "CAN 自检",
                Location = new Point(510, 10),
                Size = new Size(110, 30),
            };

            // 模拟高帧率压测（往队列里直接塞 5000 帧）
            btnStress = new Button
            {
                Text = "压测5000",
                Location = new Point(610, 10),
                Size = new Size(90, 30),
            };

            // 第 7 个按钮 —— 打开线程演示窗口
            btnThread = new Button
            {
                Text = "线程演示",
                Location = new Point(710, 10),
                Size = new Size(100, 30),
            };

            // 右下角统计标签（帧数 / 队列长度 / 速率）
            lblRate = new Label
            {
                Text = "帧: 0   队列: 0   速率: 0 帧/秒",
                Location = new Point(560, 84),
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
            };

            // 实例化进度条 bar
            bar = new ProgressBar
            {
                // 进度条的位置：X=10, Y=50
                Location = new Point(10, 50),
                // 进度条的尺寸：宽760，高24
                Size = new Size(760, 24),
                // 进度条的最小值为 0
                Minimum = 0,
                // 进度条的最大值为 100
                Maximum = 100,
                // 布局锚点：让进度条紧贴窗口顶部、左侧和右侧，窗口拉宽时它也会跟着拉宽
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            // 实例化状态标签 lblStatus
            lblStatus = new Label
            {
                // 标签文字显示 "未连接"
                Text = "未连接",
                // 标签的位置：X=10, Y=80
                Location = new Point(10, 80),
                // 自动调整大小：文字有多长，标签就自动撑多大
                AutoSize = true,
            };

            // 实例化日志文本框 log
            log = new RichTextBox
            {
                // 文本框的位置：X=10, Y=105
                Location = new Point(10, 105),
                // 文本框的尺寸：宽760，高320
                Size = new Size(760, 320),
                // 只读属性：用户只能看，不能在里面打字修改
                ReadOnly = true,
                // 背景颜色设为白色
                BackColor = Color.White,
                // 字体设为 "Consolas"（一种等宽字体，看代码很舒服），字号 9
                Font = new Font("Consolas", 9F),
                // 布局锚点：四个方向全锚定，窗口怎么拉伸，它就在四个方向跟着变
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom
                       | AnchorStyles.Left | AnchorStyles.Right,
            };

            // 把所有刚才做好的控件，全部添加到窗口里（否则它们不会显示出来）
            // AddRange 可以一次性添加多个控件（相当于 C 语言里把它们全挂到窗口的链表里）
            Controls.AddRange(new Control[]
            {
                // 把按钮、进度条、标签、日志框统统加进窗口
                btnConnect, btnDisconnect, btnErase, btnFlash,
                btnSerial,
                btnCan,
                btnStress,
                btnThread,
                bar, lblStatus, log, lblRate,
            });

            // 为“连接”按钮绑定点击事件
            // (s, e) => OnConnect() 是一个 Lambda 表达式（相当于 C 语言的回调函数）
            // 意思是：如果按钮被点击了（发生 Click 事件），就去执行 OnConnect() 函数
            btnConnect.Click += (s, e) => OnConnect();
            // 为“断开”按钮绑定点击事件，点击就执行 OnDisconnect()
            btnDisconnect.Click += (s, e) => OnDisconnect();
            // 为“擦除”按钮绑定点击事件，点击就执行 OnErase()
            btnErase.Click += (s, e) => OnErase();
            // 为“刷写”按钮绑定点击事件，点击就执行 OnFlash()
            btnFlash.Click += (s, e) => OnFlash();
            // 点它打开串口助手
            btnSerial.Click += (s, e) => OnSerial();
            btnCan.Click += (s, e) => OnCanSelfTest();
            btnStress.Click += (s, e) => OnStress();
            btnThread.Click += (s, e) => new ThreadDemoForm().Show(this);

            // 在日志框里输出一句灰色的话："界面就绪"
            AppendLog("界面就绪", Color.Gray);
        }

        // 点击“连接”按钮时，实际执行的代码
        private void OnConnect()
        {
            // 把底部状态标签的文字改成 "已连接（假的）"
            lblStatus.Text = "已连接（假的）";
            // 在日志框里输出绿色的文字："点击了：连接"
            AppendLog("点击了：连接", Color.Green);
            // 弹出一个系统提示框，显示："连接按钮通了（D3 占位）"
            MessageBox.Show("连接按钮通了（D3 占位）");
        }

        // 点击“断开”按钮时，实际执行的代码
        private void OnDisconnect()
        {
            // 把底部状态标签的文字改回 "未连接"
            lblStatus.Text = "未连接";
            // 在日志框里输出深橙色的文字："点击了：断开"
            AppendLog("点击了：断开", Color.DarkOrange);
            // 弹出一个系统提示框
            MessageBox.Show("断开按钮通了（D3 占位）");
        }

        // 点击“擦除”按钮时，实际执行的代码
        private void OnErase()
        {
            // 在日志框里输出蓝色的文字："点击了：擦除"
            AppendLog("点击了：擦除", Color.Blue);
            // 弹出一个系统提示框
            MessageBox.Show("擦除按钮通了（D3 占位）");
        }

        // 点击“刷写”按钮时，实际执行的代码
        private void OnFlash()
        {
            // 把进度条的当前进度值设置为 50（也就是走到一半）
            bar.Value = 50;
            // 在日志框里输出紫色文字："点击了：刷写，进度条 = 50"
            // $"" 是 C# 的插值字符串，大括号里的东西会被当成变量计算
            AppendLog($"点击了：刷写，进度条 = {bar.Value}", Color.Purple);
            // 弹出一个系统提示框
            MessageBox.Show("刷写按钮通了（D3 占位）");
        }

        // 点击“串口助手”按钮，打开串口调试窗口
        // Show(this) = 非模态窗口，主窗口还能操作；ShowDialog() 会锁住主窗口
        private void OnSerial()
        {
            var f = new SerialForm();
            f.Show(this);
        }

        // CAN 自检 —— 打开分析仪、发一帧 3E 00、看 ECU 回不回 7E 00
        // 注意：PortName 要填分析仪的口（你这台是 COM13），不是板子的 COM5
        private void OnCanSelfTest()
        {
            try
            {
                // 实例化之前写好的 CanChannel 类，并指定串口号为 "COM13"
                // 这个 COM13 是你插上 USB-CAN 盒子后，电脑设备管理器里虚拟出来的串口
                var can = new CanChannel { PortName = "COM13" };

                // 收线程里绝不做 UI —— 只入队，一行日志都不打
                can.FrameReceived += (id, data) => _q.Enqueue((id, data));

                // 尝试打开通道（底层就是打开 COM13 串口）
                if (!can.Open(0))
                {
                    // 如果打开失败，大概率是因为你开着官方的 USBCAN 软件，它把 COM13 占用了
                    _logger.Error("CAN 打开失败（COM13 被占用？先关掉 USBCAN 软件）");
                    return;
                }
                // 打开成功，打绿字日志。注意：USB端是 2Mbps，CAN总线端是 500kbps
                _logger.Ok("CAN 已打开 COM13 @2Mbps，总线 500k");

                // 发送一帧测试数据。
                // ID = 0x7E0（UDS诊断请求的标准ID）
                // 数据 = 02 3E 00 00 00 00 00 00（这是一个 UDS 的 0x3E 心跳包单帧）
                can.Send(0x7E0, new byte[] { 0x02, 0x3E, 0x00, 0, 0, 0, 0, 0 });
                // 打印发送日志
                _logger.Info("已发送 7E0 <- 02 3E 00 00 00 00 00 00");

                // 把刚才创建的 can 对象存到全局变量（成员变量）_can 里面
                // 这样后面写 0x22 读数据、0x27 解锁的时候，就可以直接拿 _can 来发了
                _can = can;      // 留着，后面 D9/D13 继续用
            }
            catch (Exception ex)
            {
                // 如果发生任何没预料到的异常（比如拔线了），打红字日志
                _logger.Error("CAN 自检失败: " + ex.Message);
            }
        }

        // ============================================================
        // UI 定时器批量出队（每 50ms 一次，最多取 200 帧）
        // ============================================================
        // 从队列中批量取出数据并处理（相当于“消费者”）
        private void DrainQueue()
        {
            // 记录本次取了多少帧
            int n = 0;
            // 用来记录取出的第一帧数据（用于打日志）
            // (int id, byte[] data) 这是一个“元组”，相当于临时定义了一个包含两个成员的小结构体
            (int id, byte[] data) first = (0, Array.Empty<byte>());
            // 标记这次有没有取到数据
            bool hasFirst = false;

            // 一次最多取 200 帧：取太多会卡界面，取太少队列会涨
            // 这是一个定时器，比如每 50 毫秒执行一次。每次执行最多处理 200 个，防止一次性处理几万条导致界面假死。
            // _q.TryDequeue(out var f) 意思是：尝试从队列头部拿一个数据，如果拿到了返回 true，否则 false。
            while (n < 200 && _q.TryDequeue(out var f))
            {
                // 如果是本次取出的第一帧，就把它的引用存下来
                if (!hasFirst) { first = f; hasFirst = true; }
                // 计数器加一
                n++;
                // 总帧数加一
                _frameCount++;
            }

            // 每个 tick 只打一行，避免日志刷屏（这正是 D9 要解决的问题）
            // 试想一下，如果取出了 200 帧，在屏幕上打 200 行字，那界面的滚动条会直接卡死。
            // 所以这里只把拿到的“第一帧”打出来，代表一下就行了。
            if (hasFirst)
                _logger.Info($"[CAN] {first.id:X3} <- {BitConverter.ToString(first.data)}   本 tick 共 {n} 帧");

            // 每 0.5 秒更新一次统计
            // DateTime.Now 获取当前系统时间
            var now = DateTime.Now;
            // 计算距离上次统计过了多少秒
            double sec = (now - _lastStat).TotalSeconds;

            // 如果过了 0.5 秒，就计算一次帧率
            if (sec >= 0.5)
            {
                // 帧率计算：(当前总帧数 - 上次总帧数) / 时间差
                // 比如 0.5 秒内增加了 500 帧，那 500 / 0.5 = 1000 帧/秒
                double fps = (_frameCount - _lastCount) / sec;

                // 更新界面左下角或右下角的标签
                // F0 的意思是：浮点数，保留 0 位小数
                lblRate.Text = $"帧数: {_frameCount}   队列: {_q.Count}   速率: {fps:F0} 帧/秒" + CpuMemText(now);

                // 更新“上次统计的时间”和“上次统计的总帧数”，为下一次计算做准备
                _lastStat = now;
                _lastCount = _frameCount;
            }
        }

        // 算 CPU 占用（%）和托管内存（MB），拼到统计标签后面
        private string CpuMemText(DateTime now)
        {
            double dt = (now - _lastCpuTime).TotalMilliseconds;
            if (dt <= 0) return "";

            var proc = Process.GetCurrentProcess();
            var cpu = proc.TotalProcessorTime;
            double pct = (cpu - _lastCpu).TotalMilliseconds / dt / Environment.ProcessorCount * 100.0;

            _lastCpu = cpu;
            _lastCpuTime = now;

            long memMb = GC.GetTotalMemory(false) / 1024 / 1024;
            return $"   CPU: {pct:F0}%   内存: {memMb} MB";
        }

        // 模拟 1000 帧/秒（把 5000 帧直接塞进队列）
        // 这是一个测试按钮的事件处理函数（相当于“生产者”）
        private void OnStress()
        {
            // 循环 5000 次
            for (int i = 0; i < 5000; i++)
            {
                // 往并发队列 _q 里硬塞 5000 帧假数据
                // 每一帧的 ID 都是 0x7E8，数据都是 02 7E 00...
                _q.Enqueue((0x7E8, new byte[] { 0x02, 0x7E, 0x00, 0, 0, 0, 0, 0 }));
            }

            // 在日志里打印提示
            _logger.Info("已注入 5000 帧到队列（模拟高帧率），看右下角统计");
        }

        // 你自己定义的函数：用来往日志框里加一行带颜色的字
        private void AppendLog(string text, Color color)
        {
            // 把光标（也就是下一步输入文字的位置）定位到日志框的最末尾
            log.SelectionStart = log.TextLength;
            // 取消任何选中状态（如果选中了字，打字会覆盖掉原来的内容）
            log.SelectionLength = 0;
            // 设置接下来要输入的这行字的颜色（由参数 color 决定）
            log.SelectionColor = color;
            // 把文字加进去，并在后面换行（Environment.NewLine 在 Windows 下就是 \r\n）
            log.AppendText(text + Environment.NewLine);
            // 把字体颜色改回默认颜色，以免影响下一句输入
            log.SelectionColor = log.ForeColor;
            // 让日志框的滚动条自动滚到最下面，保证用户随时看到最新的日志
            log.ScrollToCaret();
        }
    }
}