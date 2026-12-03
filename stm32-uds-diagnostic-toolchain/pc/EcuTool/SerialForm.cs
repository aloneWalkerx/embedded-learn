// 引入系统基础库（包含基础的类、异常处理、DateTime 等）
using System;
// 引入绘图库（包含 Point 坐标、Size 尺寸、Color 颜色、Font 字体等）
using System.Drawing;
// 引入文件读写库（用于保存日志文件）
using System.IO;
// 引入串口通信库（核心，提供 SerialPort 类）
using System.IO.Ports;
// 引入 LINQ 库（提供排序、查询等高级数据处理能力，比如 .OrderBy）
using System.Linq;
// 引入文本编码库（用于字符串和字节数组的互相转换）
using System.Text;
// 引入 Windows 窗口库（提供各种控件，比如按钮、下拉框）
using System.Windows.Forms;

// 定义命名空间，相当于文件夹
namespace EcuTool
{
    // 定义一个串口窗口类，继承自系统的 Form（窗口基类）
    public class SerialForm : Form
    {
        // 定义下拉框（用于选择 COM 口）
        private ComboBox cboPort = null!;
        // 定义下拉框（用于选择波特率）
        private ComboBox cboBaud = null!;
        // 定义“刷新”按钮
        private Button btnRefresh = null!;
        // 定义“打开/关闭”按钮
        private Button btnOpen = null!;
        // 定义复选框（勾选是否使用 HEX 十六进制模式）
        private CheckBox chkHex = null!;
        // 定义单行文本框（输入要发送的数据）
        private TextBox txtSend = null!;
        // 定义“发送”按钮
        private Button btnSend = null!;
        // 定义“连发1000”按钮
        private Button btnBurst = null!;
        // 定义复选框（勾选是否开启定时循环发送）
        private CheckBox chkLoop = null!;
        // 定义文本框（输入循环发送的时间间隔）
        private TextBox txtInterval = null!;
        // 定义“保存日志”按钮
        private Button btnSave = null!;
        // 定义“清空”按钮
        private Button btnClear = null!;
        // 定义多行富文本框（显示收发日志）
        private RichTextBox log = null!;
        // 定义标签（显示发送和接收的字节总数）
        private Label lblCount = null!;

        // 定义串口对象。? 表示它可能为 null（还没打开时）
        private SerialPort? _sp;
        // 定义一个自定义的日志类对象（用来封装输出带颜色日志的复杂逻辑）
        private Logger _logger = null!;
        // 定义一个 WinForms 定时器（用于循环发送功能）
        private System.Windows.Forms.Timer? _timer;
        // 记录总共发送了多少字节
        private long _txBytes;
        // 记录总共接收了多少字节
        private long _rxBytes;

        // 构造函数：创建窗体时自动执行
        public SerialForm()
        {
            // 设置窗口标题
            Text = "串口助手";
            // 设置窗口内部大小（宽760，高560）
            ClientSize = new Size(760, 560);
            // 设置窗口启动位置在父窗口中间
            StartPosition = FormStartPosition.CenterParent;

            // 调用我们写的函数：画出所有界面控件
            BuildUi();

            // 顺序：先 BuildUi（里面有 log），再挂 Logger，最后才用
            // 实例化日志对象，把刚才建好的 log 文本框传给它管理
            _logger = new Logger(log);
            // 打印第一句就绪日志
            _logger.Info("串口助手就绪");

            // 实例化定时器，默认间隔 100 毫秒
            _timer = new System.Windows.Forms.Timer { Interval = 100 };
            // 绑定定时器事件：每过 100 毫秒，就自动执行一次 SendOnce（发送数据）
            _timer.Tick += (s, e) => SendOnce();

            // 扫描电脑上插了哪些串口
            RefreshPorts();
        }

        // 画界面的核心函数
        private void BuildUi()
        {
            // 创建“端口”文字标签
            var lblPort = new Label { Text = "端口", Location = new Point(10, 14), AutoSize = true };

            // 创建端口下拉框
            cboPort = new ComboBox
            {
                // 位置 X=55, Y=10
                Location = new Point(55, 10),
                // 宽100，高25
                Size = new Size(100, 25),
                // 只能下拉选择，不能自己手打
                DropDownStyle = ComboBoxStyle.DropDownList,
            };

            // 创建刷新按钮
            btnRefresh = new Button { Text = "刷新", Location = new Point(160, 10), Size = new Size(60, 35) };

            // 创建“波特率”文字标签
            var lblBaud = new Label { Text = "波特率", Location = new Point(230, 14), AutoSize = true };

            // 创建波特率下拉框
            cboBaud = new ComboBox
            {
                Location = new Point(300, 10),
                Size = new Size(110, 25),
                DropDownStyle = ComboBoxStyle.DropDown,
            };
            // 添加两个可选项
            cboBaud.Items.AddRange(new object[] { "115200", "2000000" });
            // 默认选 115200
            cboBaud.Text = "115200";

            // 创建打开/关闭按钮
            btnOpen = new Button { Text = "打开", Location = new Point(418, 10), Size = new Size(80, 35) };

            // 创建 HEX 复选框
            chkHex = new CheckBox { Text = "HEX", Location = new Point(508, 12), AutoSize = true, Checked = true };

            // 创建发送数据输入框
            txtSend = new TextBox
            {
                Location = new Point(10, 48),
                Size = new Size(560, 25),
                Text = "AA 55 01 02 03",
            };

            // 创建发送按钮
            btnSend = new Button { Text = "发送", Location = new Point(580, 46), Size = new Size(80, 36) };
            // 创建连发测试按钮
            btnBurst = new Button { Text = "连发1000", Location = new Point(665, 46), Size = new Size(100, 36) };

            // 创建“循环发送”复选框
            chkLoop = new CheckBox { Text = "循环发送", Location = new Point(10, 88), AutoSize = true };
            // 创建间隔时间输入框
            txtInterval = new TextBox { Location = new Point(120, 86), Size = new Size(75, 25), Text = "100" };
            // 创建“ms”单位文字标签
            var lblMs = new Label { Text = "ms", Location = new Point(195, 90), AutoSize = true };

            // 创建“保存日志”按钮
            btnSave = new Button { Text = "保存日志", Location = new Point(230, 84), Size = new Size(90, 36) };
            // 创建“清空”按钮
            btnClear = new Button { Text = "清空", Location = new Point(330, 84), Size = new Size(70, 36) };

            // 创建日志显示框
            log = new RichTextBox
            {
                Location = new Point(10, 120),
                Size = new Size(740, 400),
                ReadOnly = true,               // 只能读不能写
                BackColor = Color.White,       // 白色背景
                Font = new Font("Consolas", 9F), // 等宽字体
                // 随着窗口拉伸，自动调整大小
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom
                       | AnchorStyles.Left | AnchorStyles.Right,
            };

            // 创建底部的收发字节计数器标签
            lblCount = new Label
            {
                Text = "TX: 0 B    RX: 0 B",
                Location = new Point(10, 530),
                AutoSize = true,
                // 锚定在左下角，窗口拉伸时位置不变
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left,
            };

            // 把所有控件添加到窗体
            Controls.AddRange(new Control[]
            {
                lblPort, cboPort, btnRefresh, lblBaud, cboBaud, btnOpen,
                chkHex, txtSend, btnSend, btnBurst,
                chkLoop, txtInterval, lblMs, btnSave, btnClear,
                log, lblCount,
            });

            // 绑定各种按钮的点击事件
            btnRefresh.Click += (s, e) => RefreshPorts();
            btnOpen.Click += (s, e) => ToggleOpen();
            btnSend.Click += (s, e) => SendOnce();
            btnBurst.Click += (s, e) => SendBurst();
            btnSave.Click += (s, e) => SaveLog();
            btnClear.Click += (s, e) => ClearLog();
            // 绑定复选框状态改变事件：一勾选或取消，就执行 OnLoopChanged
            chkLoop.CheckedChanged += (s, e) => OnLoopChanged();

            // 窗口关闭时，安全关闭串口（quiet:true 表示不要弹日志，因为窗口都关了）
            FormClosed += (s, e) => ClosePortSafe(quiet: true);
        }

        // 扫描并刷新可用串口列表
        private void RefreshPorts()
        {
            // 获取所有 COM 口并排序
            var ports = SerialPort.GetPortNames().OrderBy(p => p).ToArray();
            // 清空下拉框
            cboPort.Items.Clear();
            // 重新加入
            cboPort.Items.AddRange(ports);
            // 默认选中第一个
            if (ports.Length > 0 && cboPort.SelectedIndex < 0)
                cboPort.SelectedIndex = 0;

            // 在日志里打印结果
            _logger.Info("端口: " + (ports.Length == 0 ? "(没找到)" : string.Join(", ", ports)));
        }

        // 切换串口的打开/关闭状态
        private void ToggleOpen()
        {
            // 如果已经打开，就去执行关闭
            if (_sp != null && _sp.IsOpen)
            {
                ClosePortSafe();
                return;
            }

            // 防呆：没选端口
            if (string.IsNullOrWhiteSpace(cboPort.Text))
            {
                _logger.Warn("先选一个端口（点“刷新”）");
                return;
            }
            // 防呆：波特率填错
            if (!int.TryParse(cboBaud.Text, out int baud) || baud <= 0)
            {
                _logger.Warn("波特率不对，填 115200 或 2000000");
                return;
            }

            try
            {
                // 实例化串口对象
                var sp = new SerialPort(cboPort.Text, baud, Parity.None, 8, StopBits.One)
                {
                    ReadTimeout = 500,
                    WriteTimeout = 500,
                };
                // 绑定数据接收和错误回调
                sp.DataReceived += OnData;
                sp.ErrorReceived += OnError;
                // 真正打开串口
                sp.Open();
                // 保存状态
                _sp = sp;
                btnOpen.Text = "关闭";
                _logger.Ok($"已打开 {cboPort.Text} @ {baud} 8N1");
            }
            // 特定捕获：端口被占用的情况
            catch (UnauthorizedAccessException ex)
            {
                _logger.Error("打开失败（端口被占用？）: " + ex.Message);
            }
            // 通用捕获：其他错误
            catch (Exception ex)
            {
                _logger.Error("打开失败: " + ex.Message);
            }
        }

        // 安全关闭串口（清理定时器、释放资源）
        private void ClosePortSafe(bool quiet = false)
        {
            // 一定要先停掉定时器，防止还在循环发送时把串口关了导致崩溃
            _timer?.Stop();
            // 取消勾选循环发送
            if (chkLoop.Checked) chkLoop.Checked = false;

            try
            {
                if (_sp != null)
                {
                    // 解绑事件
                    _sp.DataReceived -= OnData;
                    _sp.ErrorReceived -= OnError;
                    // 关闭并释放
                    if (_sp.IsOpen) _sp.Close();
                    _sp.Dispose();
                }
            }
            catch (Exception ex)
            {
                _logger?.Error("关闭时出错: " + ex.Message);
            }
            finally
            {
                // 无论成败，都重置状态
                _sp = null;
                btnOpen.Text = "打开";
                if (!quiet) _logger?.Info("已关闭");
            }
        }

        // 串口接收回调（后台线程）
        private void OnData(object s, SerialDataReceivedEventArgs e)
        {
            try
            {
                var sp = _sp;
                if (sp == null || !sp.IsOpen) return;

                int n = sp.BytesToRead;
                if (n <= 0) return;

                var buf = new byte[n];
                sp.Read(buf, 0, n);
                // 累加接收字节计数
                _rxBytes += n;

                // 【跨线程安全】回到主线程去更新界面和日志
                BeginInvoke(new Action(() =>
                {
                    AppendRx(buf);
                    UpdateCount();
                }));
            }
            catch (Exception ex)
            {
                try
                {
                    // 如果接收出错，主线程里打印错误，并安全关闭串口
                    BeginInvoke(new Action(() =>
                    {
                        _logger.Error("接收异常: " + ex.Message);
                        ClosePortSafe();
                    }));
                }
                catch { }
            }
        }

        // 串口底层硬件错误回调
        private void OnError(object s, SerialErrorReceivedEventArgs e)
        {
            // 同样的跨线程安全操作
            try { BeginInvoke(new Action(() => _logger.Warn("串口错误: " + e.EventType))); }
            catch { }
        }

        // 把接收到的数据显示到日志里
        private void AppendRx(byte[] buf)
        {
            if (chkHex.Checked)
                // 如果是 HEX 模式，就转成 AA-55-01 这种格式
                _logger.Info($"RX({buf.Length}): {BitConverter.ToString(buf)}");
            else
            {
                // 如果是文本模式，就转成 ASCII 字符串（顺便把回车换行替换成可见字符）
                string text = Encoding.ASCII.GetString(buf).Replace("\r", "\\r").Replace("\n", "\\n");
                _logger.Info($"RX({buf.Length}): {text}");
            }
        }

        // 发送一次数据
        private void SendOnce()
        {
            // 防呆：没开串口
            if (_sp == null || !_sp.IsOpen)
            {
                _logger.Warn("串口没打开");
                // 如果是在循环发送状态，就赶紧停掉
                if (chkLoop.Checked) chkLoop.Checked = false;
                return;
            }

            // 准备数据
            byte[] data;
            if (chkHex.Checked)
            {
                // 如果解析失败，提示并停止循环
                if (!TryParseHex(txtSend.Text, out data))
                {
                    _logger.Warn("HEX 格式不对，示例：AA 55 01 02 03");
                    if (chkLoop.Checked) chkLoop.Checked = false;
                    return;
                }
            }
            else
            {
                data = Encoding.ASCII.GetBytes(txtSend.Text);
            }

            try
            {
                // 发送数据
                _sp.Write(data, 0, data.Length);
                // 累加发送字节
                _txBytes += data.Length;

                // 【优化】如果是循环发送，就不打印 TX 日志了，否则一秒钟十次日志框会卡死
                if (!chkLoop.Checked)
                    _logger.Info($"TX({data.Length}): {BitConverter.ToString(data)}");

                // 更新底部计数
                UpdateCount();
            }
            catch (Exception ex)
            {
                _logger.Error("发送失败: " + ex.Message);
                // 发送失败（比如线被拔了），直接关掉串口
                ClosePortSafe();
            }
        }

        // 连发 1000 个字节（用来压力测试）
        private void SendBurst()
        {
            if (_sp == null || !_sp.IsOpen)
            {
                _logger.Warn("串口没打开");
                return;
            }

            // 生成 0, 1, 2... 255, 0, 1... 的 1000 个字节
            var data = new byte[1000];
            for (int i = 0; i < data.Length; i++)
                data[i] = (byte)(i & 0xFF);

            try
            {
                _sp.Write(data, 0, data.Length);
                _txBytes += data.Length;
                _logger.Info("TX(1000): 00 01 02 … FF 00 …");
                UpdateCount();
            }
            catch (Exception ex)
            {
                _logger.Error("连发失败: " + ex.Message);
                ClosePortSafe();
            }
        }

        // 处理“循环发送”复选框状态改变
        private void OnLoopChanged()
        {
            // 如果取消了勾选，就停掉定时器
            if (!chkLoop.Checked)
            {
                _timer?.Stop();
                _logger.Info("循环发送已停止");
                return;
            }

            // 防呆：如果串口没开，不准循环
            if (_sp == null || !_sp.IsOpen)
            {
                _logger.Warn("先打开串口再循环发送");
                chkLoop.Checked = false;
                return;
            }
            // 防呆：间隔时间必须 >= 10ms
            if (!int.TryParse(txtInterval.Text, out int ms) || ms < 10)
            {
                _logger.Warn("间隔要 ≥ 10ms");
                chkLoop.Checked = false;
                return;
            }

            // 设置定时器时间并启动
            _timer!.Interval = ms;
            _timer.Start();
            _logger.Ok($"开始循环发送，每 {ms} ms 一帧");
        }

        // 保存日志到文件
        private void SaveLog()
        {
            // using var 是 C# 的语法糖，离开作用域后自动释放资源（相当于 C 语言的 fclose）
            using var dlg = new SaveFileDialog
            {
                // 过滤器：只能选 txt 或所有文件
                Filter = "文本文件|*.txt|所有文件|*.*",
                // 默认文件名：serial-20231027-153000.txt
                FileName = $"serial-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            };
            // 如果用户没点“确定”，直接返回
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                // 把文本框里的所有内容以 UTF8 编码写进文件
                File.WriteAllText(dlg.FileName, log.Text, Encoding.UTF8);
                _logger.Ok("日志已保存: " + dlg.FileName);
            }
            catch (Exception ex)
            {
                _logger.Error("保存失败: " + ex.Message);
            }
        }

        // 清空日志和计数器
        private void ClearLog()
        {
            log.Clear();
            _txBytes = 0;
            _rxBytes = 0;
            UpdateCount();
            _logger.Info("日志已清空");
        }

        // 更新底部的 TX / RX 字节数显示
        private void UpdateCount()
        {
            lblCount.Text = $"TX: {_txBytes} B    RX: {_rxBytes} B";
        }

        // 核心工具函数：把 "AA 55 01" 这样的字符串解析成字节数组
        private static bool TryParseHex(string input, out byte[] data)
        {
            data = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(input)) return false;

            // 把逗号、减号替换成空格，然后按空格拆开
            var parts = input.Replace(",", " ").Replace("-", " ")
                               .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // 准备一个列表装解析出的字节
            var list = new System.Collections.Generic.List<byte>(parts.Length);
            foreach (var p in parts)
            {
                // 每个字符串长度不能超过2，且必须能解析成 16 进制字节
                if (p.Length > 2 || !byte.TryParse(p, System.Globalization.NumberStyles.HexNumber,
                                                   null, out byte b))
                    return false;
                list.Add(b);
            }
            // 转成数组返回
            data = list.ToArray();
            return data.Length > 0;
        }
    }
}