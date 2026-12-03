// 引入系统基础库（包含基本的类，比如异常处理、数组处理、字符串等）
using System;
// 引入绘图库（包含 Point、Size、Color、Font 等用于界面布局的类）
using System.Drawing;
// 引入串口通信库（核心，提供了 SerialPort 类）
using System.IO.Ports;
// 引入 LINQ 库（提供排序、查询等高级数据处理能力，比如后面的 .OrderBy）
using System.Linq;
// 引入文本编码库（用于把字节数组转成字符串，或者把字符串转成字节数组）
using System.Text;
// 引入 Windows 窗口库（提供 Form、ComboBox、Button 等窗口控件）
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
        // 定义复选框（用于勾选是否以 HEX 十六进制显示和发送）
        private CheckBox chkHex = null!;
        // 定义单行文本框（用于输入要发送的数据）
        private TextBox txtSend = null!;
        // 定义“发送”按钮
        private Button btnSend = null!;
        // 定义“连发1000”测试按钮
        private Button btnBurst = null!;
        // 定义多行富文本框（用于显示收发日志）
        private RichTextBox log = null!;

        // 定义串口对象。? 表示它可能为 null（因为还没打开）
        private SerialPort? _sp;

        //定义日志对象
        private Logger _logger = null!;
        // 构造函数，创建窗口时执行
        public SerialForm()
        {
            // 设置窗口标题文字
            Text = "串口助手";
            // 设置窗口内部客户区的大小（宽760，高520）
            ClientSize = new Size(760, 520);
            // 设置窗口启动时在屏幕居中
            StartPosition = FormStartPosition.CenterParent;
            // 调用自己的函数，画出界面
            BuildUi();
            // ★ 顺序很重要：log 控件是在 BuildUi() 里创建的，
            //   所以 Logger 必须等 BuildUi() 执行完才能挂上去，
            //   否则 new Logger(log) 里的 log 还是 null，一用就空引用。
            _logger = new Logger(log);
            _logger.Info("串口助手就绪（日志已启用）");
            // 调用自己的函数，扫描电脑上插了哪些串口
            RefreshPorts();
            // 构造函数结束
        }

        // 画界面的函数
        private void BuildUi()
        {
            // 创建一个“端口”文字标签。使用 var 让编译器自动推断类型
            var lblPort = new Label { Text = "端口", Location = new Point(10, 14), AutoSize = true };

            // 创建端口下拉框
            cboPort = new ComboBox
            {
                // 位置 X=55, Y=10
                Location = new Point(55, 10),
                // 尺寸 宽100, 高25
                Size = new Size(100, 25),
                // 设置为只能下拉选择，不能自己手打乱输
                DropDownStyle = ComboBoxStyle.DropDownList,
            };

            // 创建刷新按钮
            btnRefresh = new Button
            {
                Text = "刷新",
                Location = new Point(165, 10),
                Size = new Size(60, 30),
            };

            // 创建“波特率”文字标签
            var lblBaud = new Label { Text = "波特率", Location = new Point(230, 14), AutoSize = true };

            // 创建波特率下拉框
            cboBaud = new ComboBox
            {
                Location = new Point(295, 10),
                Size = new Size(110, 25),
                // 允许下拉选择，也允许用户自己手打输入其他波特率
                DropDownStyle = ComboBoxStyle.DropDown,
            };
            // 往下拉框里添加两个常用的波特率选项
            cboBaud.Items.AddRange(new object[] { "115200", "2000000" });
            // 默认显示 115200
            cboBaud.Text = "115200";

            // 创建打开/关闭按钮
            btnOpen = new Button
            {
                Text = "打开",
                Location = new Point(415, 10),
                Size = new Size(80, 30),
            };

            // 创建 HEX 复选框
            chkHex = new CheckBox
            {
                Text = "HEX",
                Location = new Point(510, 12),
                AutoSize = true,
                // 默认勾选，表示默认使用十六进制模式
                Checked = true,
            };

            // 创建发送输入框
            txtSend = new TextBox
            {
                Location = new Point(10, 48),
                Size = new Size(560, 25),
                // 默认填一些测试数据
                Text = "AA 55 01 02 03",
            };

            // 创建发送按钮
            btnSend = new Button
            {
                Text = "发送",
                Location = new Point(580, 46),
                Size = new Size(80, 33),
            };

            // 创建连发测试按钮
            btnBurst = new Button
            {
                Text = "连发1000",
                Location = new Point(665, 46),
                Size = new Size(85, 33),
            };

            // 创建日志显示框
            log = new RichTextBox
            {
                Location = new Point(10, 85),
                Size = new Size(740, 425),
                ReadOnly = true,
                BackColor = Color.White,
                Font = new Font("Consolas", 9F),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom
                       | AnchorStyles.Left | AnchorStyles.Right,
            };

            // 把刚才创建的所有控件，统统塞进窗口里
            Controls.AddRange(new Control[]
            {
                lblPort, cboPort, btnRefresh, lblBaud, cboBaud, btnOpen,
                chkHex, txtSend, btnSend, btnBurst, log,
            });

            // 绑定按钮的点击事件（点击时去执行对应的函数）
            btnRefresh.Click += (s, e) => RefreshPorts();
            // 绑定“打开/关闭”按钮
            btnOpen.Click += (s, e) => ToggleOpen();
            // 绑定“发送”按钮
            btnSend.Click += (s, e) => SendOnce();
            // 绑定“连发”按钮
            btnBurst.Click += (s, e) => SendBurst();

            // 当窗口被用户关掉时，执行 ClosePort 函数，防止串口一直被占用
            FormClosed += (s, e) => ClosePort();
            // 画界面结束
        }

        // ============================================================
        // 串口：打开 / 关闭
        // ============================================================

        // 扫描电脑上的可用串口，刷新到下拉框里
        private void RefreshPorts()
        {
            // 获取电脑上所有的 COM 口名称，排个序，转成数组（比如 ["COM1", "COM3"]）
            var ports = SerialPort.GetPortNames().OrderBy(p => p).ToArray();
            // 先把下拉框里旧的列表清空
            cboPort.Items.Clear();
            // 把新找出来的串口名字加进去
            cboPort.Items.AddRange(ports);
            // 如果找到了串口，且当前没选中任何项，就默认选中第一个
            if (ports.Length > 0 && cboPort.SelectedIndex < 0)
                cboPort.SelectedIndex = 0;

            // 在日志里打印找到了哪些串口
            _logger.Info("端口: " + (ports.Length == 0 ? "(没找到)" : string.Join(", ", ports)));
        }

        // 打开或关闭串口（点同一个按钮切换状态）
        private void ToggleOpen()
        {
            // 如果串口对象存在，并且已经是打开状态，那就走关闭逻辑
            if (_sp != null && _sp.IsOpen)
            {
                ClosePort();
                return;
            }

            // 防呆：如果下拉框里没选端口
            if (string.IsNullOrWhiteSpace(cboPort.Text))
            {
                _logger.Info("先选一个端口（点“刷新”）");
                return;
            }
            // 防呆：把波特率输入框的文字转成数字，如果转换失败或<=0，说明乱填的
            if (!int.TryParse(cboBaud.Text, out int baud) || baud <= 0)
            {
                _logger.Info("波特率不对，填 115200 或 2000000");
                return;
            }

            try
            {
                // 核心！创建一个串口对象：参数分别是（端口名，波特率，校验位None，数据位8，停止位1）
                var sp = new SerialPort(cboPort.Text, baud, Parity.None, 8, StopBits.One)
                {
                    // 设置读取超时 500 毫秒
                    ReadTimeout = 500,
                    // 设置写入超时 500 毫秒
                    WriteTimeout = 500,
                };
                // 绑定接收数据事件：只要硬件收到数据，就会自动执行 OnData 函数
                sp.DataReceived += OnData;
                // 真正让硬件打开串口
                sp.Open();
                // 把刚才创建好的对象存到全局变量里
                _sp = sp;
                // 按钮文字变成“关闭”
                btnOpen.Text = "关闭";
                _logger.Ok($"已打开 {cboPort.Text} @ {baud} 8N1");
            }
            catch (Exception ex)
            {
                // 如果打开失败（比如被别的软件占用了），把对象置空，恢复按钮文字，打印红色报错
                _sp = null;
                btnOpen.Text = "打开";
                _logger.Error("打开失败: " + ex.Message);
            }
        }

        // 安全关闭串口
        private void ClosePort()
        {
            try
            {
                if (_sp != null)
                {
                    // 先取消事件绑定（防止关闭时还在触发接收）
                    _sp.DataReceived -= OnData;
                    // 如果确实开着，就关掉
                    if (_sp.IsOpen) _sp.Close();
                    // 释放对象占用的系统资源
                    _sp.Dispose();
                }
            }
            catch (Exception ex)
            {
                _logger.Info("关闭时出错: " + ex.Message);
            }
            finally
            {
                // 不管成功失败，finally 里的代码一定会执行
                _sp = null;
                btnOpen.Text = "打开";
                _logger.Info("已关闭");
            }
        }

        // 接收数据回调函数（后台线程自动调用）
        private void OnData(object s, SerialDataReceivedEventArgs e)
        {
            try
            {
                var sp = _sp;
                // 防呆：如果串口为空或没开，直接退出
                if (sp == null || !sp.IsOpen) return;

                // 看看硬件缓冲区里收到了几个字节
                int n = sp.BytesToRead;
                if (n <= 0) return;

                // 搞个数组准备装数据
                var buf = new byte[n];
                // 把数据从硬件缓冲区读出来，装进数组 buf 里
                sp.Read(buf, 0, n);

                // 【核心难点】串口接收是在后台线程跑，但界面控件只能在主线程改！
                // BeginInvoke 的意思是：把任务发回主线程去排队执行，防止程序崩溃
                BeginInvoke(new Action(() => AppendRx(buf)));
            }
            catch (Exception ex)
            {
                // 异常处理：如果窗口关了，这里可能会报错，用 try-catch 吞掉
                try { BeginInvoke(new Action(() => _logger.Error("接收异常: " + ex.Message))); }
                catch { /* 窗口已关，忽略 */ }
            }
        }

        // 把收到的字节数组显示到日志里
        private void AppendRx(byte[] buf)
        {
            // 如果勾选了 HEX 模式
            if (chkHex.Checked)
                // BitConverter.ToString 自动把字节数组转成 "AA-55-01" 这种格式
                _logger.Info($"RX({buf.Length}): {BitConverter.ToString(buf)}");
            else
            {
                // 如果是普通文本模式，把字节翻译成 ASCII 码
                string text = Encoding.ASCII.GetString(buf).Replace("\r", "\\r").Replace("\n", "\\n");
                _logger.Info($"RX({buf.Length}): {text}");
            }
        }

        // 发送一次数据
        private void SendOnce()
        {
            // 防呆：没开串口不许发
            if (_sp == null || !_sp.IsOpen)
            {
                _logger.Info("串口没打开");
                return;
            }

            // 准备一个字节数组，用来装待会真正要发的数据
            byte[] data;
            // 如果是 HEX 模式
            if (chkHex.Checked)
            {
                // 尝试把 "AA 55 01" 这种字符串解析成真正的字节数组
                if (!TryParseHex(txtSend.Text, out data))
                {
                    _logger.Info("HEX 格式不对，示例：AA 55 01 02 03");
                    return;
                }
            }
            else
            {
                // 如果是普通文本模式，直接把用户打进去的字符串转成 ASCII 字节数组
                data = Encoding.ASCII.GetBytes(txtSend.Text);
            }

            try
            {
                // 真正发送数据
                _sp.Write(data, 0, data.Length);
                // 在日志里打印发出了什么
                _logger.Info($"TX({data.Length}): {BitConverter.ToString(data)}");
            }
            catch (Exception ex)
            {
                _logger.Info("发送失败: " + ex.Message);
            }
        }

        // 连发 1000 个字节测试（测试底层硬件会不会丢数据）
        private void SendBurst()
        {
            if (_sp == null || !_sp.IsOpen)
            {
                _logger.Info("串口没打开");
                return;
            }

            // 定义 1000 个字节的数组
            var data = new byte[1000];
            for (int i = 0; i < data.Length; i++)
                // 填充数据：0,1,2...255,0,1... 循环
                data[i] = (byte)(i & 0xFF);

            try
            {
                // 一口气发出 1000 个字节
                _sp.Write(data, 0, data.Length);
                _logger.Info($"TX(1000): 00 01 02 … FF 00 …（第 1 字节 00、第 256 字节 FF）");
            }
            catch (Exception ex)
            {
                _logger.Info("连发失败: " + ex.Message);
            }
        }

        // 把字符串 "AA 55 01" 解析为字节数组 {0xAA, 0x55, 0x01}
        private static bool TryParseHex(string input, out byte[] data)
        {
            // 默认给个空数组
            data = Array.Empty<byte>();
            if (string.IsNullOrWhiteSpace(input)) return false;

            // 把逗号、减号全都替换成空格，然后按空格切开成字符串数组
            var parts = input.Replace(",", " ").Replace("-", " ")
                               .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // 准备一个新的集合用来装解析出来的字节
            var list = new System.Collections.Generic.List<byte>(parts.Length);
            foreach (var p in parts)
            {
                // 每个切出来的字符串长度不能大于2，而且必须能按16进制解析
                // 如果有一个不对，直接返回失败
                if (p.Length > 2 || !byte.TryParse(p, System.Globalization.NumberStyles.HexNumber,
                                                   null, out byte b))
                    return false;
                list.Add(b);
            }
            // 转成数组并返回成功
            data = list.ToArray();
            return data.Length > 0;
        }

        // 通用的日志输出函数
        private void AppendLog(string text, Color color)
        {
            log.SelectionStart = log.TextLength;
            log.SelectionLength = 0;
            log.SelectionColor = color;
            log.AppendText(text + Environment.NewLine);
            log.SelectionColor = log.ForeColor;
            log.ScrollToCaret();
        }
        // 类结束
    }
    // 命名空间结束
}