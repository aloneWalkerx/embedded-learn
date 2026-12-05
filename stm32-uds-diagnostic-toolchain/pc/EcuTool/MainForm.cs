// ============================================================
// D13 收发界面（逐行注释版）
// 这个文件负责：窗口上所有控件、连接/断开、发 HEX 请求、收帧入队、定时刷新 UI
// ============================================================

// 引入系统基础库：提供 Console、DateTime、Exception、Array、BitConverter 等
using System;
// 引入绘图库：Point（坐标）、Size（尺寸）、Color（颜色）、Font（字体）
using System.Drawing;
// 引入窗口库：Form（窗口）、Button、TextBox、Label、RichTextBox、ComboBox、Timer
using System.Windows.Forms;
// 引入“线程安全队列” ConcurrentQueue：收线程入队、UI 线程出队，不用自己加锁
using System.Collections.Concurrent;
// 引入诊断库：Process.GetCurrentProcess() 用来读 CPU 时间
using System.Diagnostics;
// 引入串口库：SerialPort.GetPortNames() 枚举本机 COM 口
using System.IO.Ports;
// 引入 LINQ：OrderBy 排序、ToArray 转数组、Array.IndexOf 找下标
using System.Linq;
// 引入文本库：Encoding（这里备用，D15 之后会用到）
using System.Text;
// 引入 Task：ReadVin 里用 Task.Run 把阻塞的收发丢到线程池
using System.Threading.Tasks;

// 命名空间：相当于 Java 的 package，全项目统一叫 EcuTool
namespace EcuTool
{
    // partial：这个类分两个文件写（本文件 + MainForm.Designer.cs），编译时合并
    // : Form 表示继承自系统的“窗口”类
    public partial class MainForm : Form
    {
        // ============================================================
        // 一、控件字段
        // ============================================================
        // = null!：告诉编译器“我现在先不给它赋值，但保证构造函数里一定赋”，避免可空警告
        // private：只有本类能用（封装）

        // 端口下拉框（COM5 / COM13 …）
        private ComboBox cboPort = null!;
        // “连接 500k”按钮
        private Button btnConnect = null!;
        // “断开”按钮
        private Button btnDisconnect = null!;
        // “串口助手”按钮：打开 D4 那个串口助手窗口
        private Button btnSerial = null!;
        // “CAN 自检”按钮：连接 + 发一帧 3E 00
        private Button btnSelfTest = null!;
        // “压测5000”按钮：往队列里塞 5000 帧，模拟高帧率
        private Button btnStress = null!;
        // “线程演示”按钮：打开 D10 的 Invoke/BeginInvoke 对比窗口
        private Button btnThread = null!;
        // 读 VIN 按钮
        private Button btnVin = null!;
        // 请求输入框（HEX 文本，例如 "02 3E 00 00 00 00 00 00"）
        private TextBox txtReq = null!;
        // “发送”按钮
        private Button btnSend = null!;
        // 快捷按钮：填好 3E 00 并发送
        private Button btnQuick3E = null!;
        // 快捷按钮：填好 10 03 并发送
        private Button btnQuick1003 = null!;
        // 进度条（D13 暂时不用，留给后面刷写显示进度）
        private ProgressBar bar = null!;
        // 左下角状态文字（“未连接” / “已连接 COM13 @500kbps”）
        private Label lblStatus = null!;
        // 右下角统计文字（帧数 / 队列 / 速率 / CPU / 内存）
        private Label lblRate = null!;
        // 日志框（只读、等宽字体、能上色）
        private RichTextBox log = null!;

        // ============================================================
        // 二、状态字段（不显示在界面上，但程序运行时要记）
        // ============================================================

        // 日志对象：带时间戳 + 4 级颜色 + 线程安全（内部 BeginInvoke）
        private Logger _logger = null!;
        // 当前使用的 CAN 通道；null 表示“没连接”
        private ICanChannel? _can;
        // ISO-TP 传输层（D15）：负责分包/拼包
        private IsoTp? _tp;
        // 收线程 → 队列；UI 每 50ms 从这里批量取
        // (int id, byte[] data) 是“值元组”：临时造一个只有两个字段的小结构
        private readonly ConcurrentQueue<(int id, byte[] data)> _q = new();
        // UI 定时器（注意：是 WinForms 的 Timer，不是 System.Threading.Timer）
        private System.Windows.Forms.Timer? _uiTimer;
        // 累计收到的帧数
        private long _frameCount;
        // 上一次统计时的帧数（用来算“这 0.5 秒收了多少帧”）
        private long _lastCount;
        // 上一次统计的时间
        private DateTime _lastStat = DateTime.Now;
        // 上一次采样时的进程 CPU 时间（TimeSpan 表示一段时间）
        private TimeSpan _lastCpu;
        // 上一次 CPU 采样的时间
        private DateTime _lastCpuTime = DateTime.Now;

        // ============================================================
        // 三、构造函数：new MainForm() 时自动执行
        // ============================================================
        public MainForm()
        {
            // 调用 Designer 里自动生成的代码：设置窗口标题、初始尺寸等
            InitializeComponent();

            // 用代码创建所有控件（本文件的重点）
            BuildUi();

            // ★ 顺序很重要：log 控件是 BuildUi() 里创建的，
            //   所以 Logger 必须等 BuildUi() 执行完才能挂上去
            _logger = new Logger(log);
            // 打第一条日志（INFO 级，蓝色）
            _logger.Info("主窗口就绪（D13）");

            // 创建 UI 定时器：每 50ms 触发一次
            _uiTimer = new System.Windows.Forms.Timer { Interval = 50 };
            // Tick = 定时器到点的回调；这里调用 DrainQueue 批量取队列
            _uiTimer.Tick += (s, e) => DrainQueue();
            // 启动定时器（不启动就不会刷界面）
            _uiTimer.Start();

            // 扫描本机串口，填进下拉框
            RefreshPorts();
            // 根据“是否已连接”设置按钮灰/亮
            UpdateButtons();
        }

        // Designer 里绑定了 Load 事件（this.Load += MainForm_Load），所以这个方法必须存在
        // Load = 窗口第一次显示之前触发；这里暂时不用
        private void MainForm_Load(object sender, EventArgs e)
        {
        }

        // ============================================================
        // 四、建界面：所有控件在这里 new 出来并摆位置
        // ============================================================
        private void BuildUi()
        {
            // 客户区尺寸（不含标题栏）：宽 800、高 640
            // 比 Designer 默认的 450 高，因为要多放一行“请求 HEX”
            ClientSize = new Size(880, 640);

            // 标签“端口”：AutoSize=true 表示宽度随文字自动撑开
            var lblPort = new Label { Text = "端口", Location = new Point(10, 14), AutoSize = true };

            // 端口下拉框
            cboPort = new ComboBox
            {
                Location = new Point(55, 10),                       // 左上角坐标
                Size = new Size(100, 25),                           // 宽 100、高 25
                DropDownStyle = ComboBoxStyle.DropDownList,         // 只能选，不能手输
            };

            // 第 1 行按钮：连接 / 断开 / 串口助手 / 自检 / 压测 / 线程演示
            // 对象初始化器 { 属性 = 值 } ：new 完立刻赋值，省掉 temp.X = ...
            btnConnect = new Button { Text = "连接 500k", Location = new Point(165, 10), Size = new Size(100, 30) };
            btnDisconnect = new Button { Text = "断开", Location = new Point(275, 10), Size = new Size(80, 30) };
            btnSerial = new Button { Text = "串口助手", Location = new Point(365, 10), Size = new Size(90, 30) };
            btnSelfTest = new Button { Text = "CAN 自检", Location = new Point(465, 10), Size = new Size(90, 30) };
            btnStress = new Button { Text = "压测5000", Location = new Point(565, 10), Size = new Size(90, 30) };
            btnThread = new Button { Text = "线程演示", Location = new Point(665, 10), Size = new Size(90, 30) };
            // 读 VIN（走 ISO-TP 多帧）
            btnVin = new Button { Text = "读 VIN", Location = new Point(760, 10), Size = new Size(90, 30) };

            // 标签“请求 HEX”
            var lblReq = new Label { Text = "请求 HEX", Location = new Point(10, 52), AutoSize = true };

            // 请求输入框
            txtReq = new TextBox
            {
                Location = new Point(75, 48),
                Size = new Size(500, 25),
                Text = "02 3E 00 00 00 00 00 00",     // 默认内容：一个 3E 00 单帧
                Font = new Font("Consolas", 9F),     // 等宽字体，看 HEX 舒服
            };

            // 发送 + 两个快捷按钮
            btnSend = new Button { Text = "发送", Location = new Point(585, 46), Size = new Size(70, 28) };
            btnQuick3E = new Button { Text = "3E 00", Location = new Point(660, 46), Size = new Size(75, 28) };
            btnQuick1003 = new Button { Text = "10 03", Location = new Point(740, 46), Size = new Size(75, 28) };

            // 进度条：0~100，左右锚定（窗口拉宽时跟着变宽）
            bar = new ProgressBar
            {
                Location = new Point(10, 84),
                Size = new Size(865, 18),
                Minimum = 0,
                Maximum = 100,
                // Anchor：声明相对窗体哪几条边固定。Top|Left|Right = 上面和左右跟着变
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            };

            // 状态标签：显示“未连接 / 已连接 COM13 @500kbps”
            lblStatus = new Label
            {
                Text = "未连接",
                Location = new Point(10, 112),
                AutoSize = true,
            };

            // 统计标签：帧数 / 队列 / 速率 / CPU / 内存
            lblRate = new Label
            {
                Text = "帧数: 0   队列: 0   速率: 0 帧/秒   CPU: 0%   内存: 0 MB",
                Location = new Point(400, 112),
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,   // 贴右上
            };

            // 日志框：只读、白底、等宽、四边锚定（窗口拉大跟着变大）
            log = new RichTextBox
            {
                Location = new Point(10, 140),
                Size = new Size(865, 470),
                ReadOnly = true,                    // 用户不能改，但程序 AppendText 仍能写
                BackColor = Color.White,
                Font = new Font("Consolas", 9F),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom
                       | AnchorStyles.Left | AnchorStyles.Right,
            };

            // ★ 控件必须挂到窗口上才会显示（new 了不等于显示）
            // Controls.AddRange：一次加一批，比逐个 Controls.Add 少写几行
            Controls.AddRange(new Control[]
            {
                lblPort, cboPort, btnConnect, btnDisconnect, btnSerial, btnSelfTest, btnStress, btnThread, btnVin,
                lblReq, txtReq, btnSend, btnQuick3E, btnQuick1003,
                bar, lblStatus, lblRate, log,
            });

            // 绑定按钮点击事件：(s, e) 是 lambda，s=触发的控件，e=事件参数
            btnConnect.Click += (s, e) => Connect();                 // 连接
            btnDisconnect.Click += (s, e) => Disconnect();           // 断开
            btnSerial.Click += (s, e) => new SerialForm().Show(this); // 打开串口助手（非模态）
            btnSelfTest.Click += (s, e) => SelfTest();               // 自检
            btnStress.Click += (s, e) => Stress();                   // 压测
            btnThread.Click += (s, e) => new ThreadDemoForm().Show(this);// 线程演示
            btnVin.Click += (s, e) => ReadVin();                        //读 VIN
            btnSend.Click += (s, e) => SendRaw();                    // 发送输入框内容
            // 快捷按钮：先改输入框文字，再发（两行写在一个 lambda 里用 ; 分隔）
            btnQuick3E.Click += (s, e) => { txtReq.Text = "02 3E 00 00 00 00 00 00"; SendRaw(); };
            btnQuick1003.Click += (s, e) => { txtReq.Text = "02 10 03 00 00 00 00 00"; SendRaw(); };

            // 窗口关闭时自动断开（quiet=true：不往已销毁的日志框里写“已断开”）
            FormClosed += (s, e) => Disconnect(quiet: true);
        }

        // ============================================================
        // 五、端口 / 连接 / 断开
        // ============================================================
        private void RefreshPorts()
        {
            // GetPortNames 返回本机所有 COM 口（如 ["COM3","COM5","COM13"]）
            // OrderBy(p => p)：按字符串排序；ToArray 转成数组
            var ports = SerialPort.GetPortNames().OrderBy(p => p).ToArray();

            // 清空旧列表再填（否则会重复）
            cboPort.Items.Clear();
            cboPort.Items.AddRange(ports);

            // 优先选中 COM13（你这台分析仪的口）；Array.IndexOf 找不到返回 -1
            int idx = Array.IndexOf(ports, "COM13");
            if (idx >= 0) cboPort.SelectedIndex = idx;
            else if (ports.Length > 0) cboPort.SelectedIndex = 0;

            // ?. 是空条件运算符：_logger 为 null 就跳过这句（构造函数里 RefreshPorts 在 _logger 之后，一般非 null）
            _logger?.Info("端口: " + (ports.Length == 0 ? "(没找到)" : string.Join(", ", ports)));
        }

        private void Connect()
        {
            // 已经连了就忽略
            if (_can != null) return;

            // IsNullOrWhiteSpace：null 或 空字符串 或 全空格 都算“没选”
            if (string.IsNullOrWhiteSpace(cboPort.Text))
            {
                _logger.Warn("先选端口（点“刷新”或重开程序）");
                return;
            }

            // 创建通道对象，并把 PortName 设成下拉框选的口
            var can = new CanChannel { PortName = cboPort.Text };

            // 订阅收帧事件：收线程里只做一件事——入队
            // 这里绝对不能写 _logger.Info，否则 1000 帧/秒时界面卡死
            can.FrameReceived += (id, data) => _q.Enqueue((id, data));

            // Open(0)：0 表示 500k；失败返回 false（被占用 / 不是分析仪口）
            if (!can.Open(0))
            {
                _logger.Error($"打开 {cboPort.Text} 失败（被占用？或者不是分析仪口）");
                return;
            }

            // 保存通道，后续发送都用它
            _can = can;
            // 给通道套一层 ISO-TP
            _tp = new IsoTp(can);
            lblStatus.Text = $"已连接 {cboPort.Text} @500kbps";
            // $"" 是字符串插值：{cboPort.Text} 会被替换成实际值
            _logger.Ok($"已连接 {cboPort.Text}（2Mbps 串口 / 500kbps 总线），请求 0x7E0，响应 0x7E8");
            // 刷新按钮的灰/亮状态
            UpdateButtons();
        }

        // quiet 是可选参数（默认 false）：Disconnect() 和 Disconnect(true) 都能调用
        private void Disconnect(bool quiet = false)
        {
            if (_can == null)
            {
                if (!quiet) _logger.Warn("当前未连接");
                return;
            }

            // try/catch：关串口可能抛异常（已经拔掉 USB 的情况）
            try { _can.Close(); } catch (Exception ex) { _logger.Error("关闭失败: " + ex.Message); }

            _can = null;
            _tp = null;
            lblStatus.Text = "未连接";
            if (!quiet) _logger.Info("已断开");
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            // 三元表达式：connected 为 true 时 = true
            bool connected = _can != null;

            // 连接：没连时才可点；断开/发送：连上才可点
            btnConnect.Enabled = !connected;
            btnDisconnect.Enabled = connected;
            btnSend.Enabled = connected;
            btnQuick3E.Enabled = connected;
            btnQuick1003.Enabled = connected;
        }

        // ============================================================
        // 六、发送一帧原始请求
        // ============================================================
        private void SendRaw()
        {
            if (_can == null)
            {
                _logger.Warn("先点“连接 500k”");
                return;
            }

            // out 参数：TryParseHex 把结果写进 data，返回是否成功
            if (!TryParseHex(txtReq.Text, out byte[] data) || data.Length == 0)
            {
                _logger.Warn("HEX 格式不对，示例：02 3E 00 00 00 00 00 00");
                return;
            }

            // 标准 CAN 数据帧最多 8 字节；更长的要 ISO-TP 分包（D15）
            if (data.Length > 8)
            {
                _logger.Warn($"单帧最多 8 字节，你输入了 {data.Length} 字节（多帧要等 D15 的 ISO-TP）");
                return;
            }

            try
            {
                // 发到 0x7E0（UDS 请求 ID）
                _can.Send(0x7E0, data);
                // BitConverter.ToString 把 byte[] 变成 "02-3E-00-..."
                _logger.Info($"TX 7E0 <- {BitConverter.ToString(data)}");
            }
            catch (Exception ex)
            {
                _logger.Error("发送失败: " + ex.Message);
                // 发送失败通常是 USB 拔了：直接收口
                Disconnect();
            }
        }

        // ============================================================
        // 七、UI 定时器：批量出队 + 刷新统计
        // ============================================================
        private void DrainQueue()
        {
            int n = 0;                                        // 本次取了多少帧
            (int id, byte[] data) first = (0, Array.Empty<byte>());  // 只记第一帧用于打印
            bool hasFirst = false;

            // 一次最多取 200 帧：取太多会卡界面，取太少队列会涨
            // TryDequeue(out var f)：队列有数据就取出来并返回 true
            while (n < 200 && _q.TryDequeue(out var f))
            {
                if (!hasFirst) { first = f; hasFirst = true; }
                n++;
                _frameCount++;
            }

            // 每个 tick 只打一行，避免日志刷屏（这正是 D9 解决的问题）
            if (hasFirst)
                _logger.Info($"RX {first.id:X3} <- {BitConverter.ToString(first.data)}   本 tick 共 {n} 帧");

            // 每 0.5 秒更新一次统计
            var now = DateTime.Now;
            double sec = (now - _lastStat).TotalSeconds;
            if (sec >= 0.5)
            {
                // 帧率 = 这半秒新增的帧数 / 时间差
                double fps = (_frameCount - _lastCount) / sec;
                // F0：浮点保留 0 位小数
                lblRate.Text = $"帧数: {_frameCount}   队列: {_q.Count}   速率: {fps:F0} 帧/秒" + CpuMemText(now);
                _lastStat = now;
                _lastCount = _frameCount;
            }
        }

        // 算 CPU 占用和托管内存，拼到统计文字后面
        private string CpuMemText(DateTime now)
        {
            // dt = 距离上次采样多少毫秒；<=0 说明时间没走，直接返回空串
            double dt = (now - _lastCpuTime).TotalMilliseconds;
            if (dt <= 0) return "";

            // 当前进程对象（不需要 Dispose，不是资源句柄）
            var proc = Process.GetCurrentProcess();
            // 进程累计占用 CPU 的时间
            var cpu = proc.TotalProcessorTime;
            // 百分比 = 本次新增 CPU 时间 / 经过时间 / 核心数 × 100
            double pct = (cpu - _lastCpu).TotalMilliseconds / dt / Environment.ProcessorCount * 100.0;

            _lastCpu = cpu;
            _lastCpuTime = now;

            // GC.GetTotalMemory(false)：不强制回收，拿当前托管堆大小（字节），转成 MB
            long memMb = GC.GetTotalMemory(false) / 1024 / 1024;
            return $"   CPU: {pct:F0}%   内存: {memMb} MB";
        }

        // ============================================================
        // 八、辅助按钮
        // ============================================================
        private void SelfTest()
        {
            // 没连接就先连；连不上就退出
            if (_can == null) { Connect(); if (_can == null) return; }

            txtReq.Text = "02 3E 00 00 00 00 00 00";
            SendRaw();
        }

        private void Stress()
        {
            // 直接往队列塞 5000 帧（不经过 CAN），用来测 UI 消费能力
            for (int i = 0; i < 5000; i++)
                _q.Enqueue((0x7E8, new byte[] { 0x02, 0x7E, 0x00, 0, 0, 0, 0, 0 }));

            _logger.Info("已注入 5000 帧到队列（模拟高帧率）");
        }

        // ============================================================
        // 八点五、D15：读 VIN（第一次走 ISO-TP 多帧）
        // ============================================================
        // async 关键字表示这个函数是“异步”的，里面可以用 await 来“暂停”而不阻塞界面
        private async void ReadVin()
        {
            // 防呆：如果 ISO-TP 对象为空（没连上 CAN），提示并退出
            if (_tp == null) { _logger.Warn("先点“连接 500k”"); return; }

            // 禁用按钮，防止用户狂点导致重复发送
            btnVin.Enabled = false;
            // 在日志里打印一条提示：我要发读 VIN 的请求了
            _logger.Info("TX 22 F1 90（读 VIN，响应会是多帧）");

            // 准备一个字节数组来装响应，默认是 null
            byte[]? resp = null;
            try
            {
                // SendThenReceive 是阻塞的，不能放 UI 线程
                // 【核心难点】因为发送后要等 2000ms 才能拿到响应。如果直接在界面线程里等，窗口就卡死了。
                // Task.Run 的作用是：把这段活儿丢给后台线程池去做，后台慢慢等，UI 该干嘛干嘛。
                // await 的作用是：主线程在这里“挂起”，把控制权交还给 Windows（界面不卡），等后台干完活了，自动回来继续执行下一行。
                resp = await Task.Run(() => _tp!.SendThenReceive(
                    new byte[] { 0x22, 0xF1, 0x90 }, 2000));
            }
            // 如果超时或底层报错，打印错误信息
            catch (Exception ex) { _logger.Error("读 VIN 失败: " + ex.Message); }
            // finally 块里的代码，无论上面成功还是失败，都绝对会执行
            finally { btnVin.Enabled = true; } // 恢复按钮可用状态

            // 如果超时了，没拿到任何数据
            if (resp == null || resp.Length == 0)
            {
                _logger.Error("读 VIN 超时（检查板子是否在 BOOT/APP、CAN 线是否接好）");
                return;
            }

            // 把收到的原始十六进制数据打印到日志里
            _logger.Info($"RX({resp.Length}): {BitConverter.ToString(resp)}");

            // 开始解析响应：
            // 条件1：长度至少 20 字节（头3字节 + VIN 17字节）
            // 条件2：首字节必须是 0x62（0x22 服务肯定响应的 SID 是 0x22+0x40 = 0x62）
            // 条件3：后两字节是 F1 90（DID 原样返回）
            if (resp.Length >= 20 && resp[0] == 0x62 && resp[1] == 0xF1 && resp[2] == 0x90)
                // 如果校验通过，把第 4 个字节（索引 3）开始的 17 个字节转成 ASCII 字符串，就是 VIN 码
                _logger.Ok("VIN = " + Encoding.ASCII.GetString(resp, 3, 17));
            else
                // 如果格式不对，说明可能收到了错误响应（比如 ECU 回了 7F 22 xx 否定响应）
                _logger.Warn("响应格式不对（期望 62 F1 90 + 17 字节 VIN）");
        }

        // ============================================================
        // 九、工具：把 "02 3E 00" / "02,3E,00" / "02-3E-00" 解析成 byte[]
        // ============================================================
        private static bool TryParseHex(string input, out byte[] data)
        {
            // out 参数必须先赋值（C# 规定），这里先给空数组
            data = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(input)) return false;

            // 把逗号、横线统一替换成空格，再按空格切开；RemoveEmptyEntries 去掉连续空格产生的空项
            var parts = input.Replace(",", " ").Replace("-", " ")
                               .Split(' ', StringSplitOptions.RemoveEmptyEntries);

            // 预分配容量，减少扩容
            var list = new System.Collections.Generic.List<byte>(parts.Length);
            foreach (var p in parts)
            {
                // 每项最多 2 个字符，且必须是合法十六进制
                // NumberStyles.HexNumber：允许 0-9 A-F
                if (p.Length > 2 || !byte.TryParse(p, System.Globalization.NumberStyles.HexNumber,
                                                   null, out byte b))
                    return false;
                list.Add(b);
            }

            data = list.ToArray();
            return data.Length > 0;
        }
    }
}
