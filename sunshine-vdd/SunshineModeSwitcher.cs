using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SunshineVdd
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new ModeSwitcherForm());
        }
    }

    internal sealed class Preset
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int Hertz;
        public readonly string Description;

        public Preset(int width, int height, int hertz, string description)
        {
            Width = width;
            Height = height;
            Hertz = hertz;
            Description = description;
        }

        public string Key
        {
            get { return Width + "x" + Height + "@" + Hertz; }
        }

        public string Label
        {
            get { return Width + "×" + Height + " @ " + Hertz + "Hz"; }
        }
    }

    internal sealed class ModeSwitcherForm : Form
    {
        private const string StatusPath = @"D:\Sunshine\vdd\vdd.status";
        private const string ModePath = @"D:\Sunshine\vdd\mode.txt";
        private const string DefaultMessage = "点击预设即可切换";
        private const string FooterText = "设置会保存到本机，重新登录和重启后仍保留。\r\n当前虚拟屏仅在 SunshineService 运行且合盖时创建。";

        private readonly Preset[] _presets;
        private readonly Dictionary<string, Button> _buttons = new Dictionary<string, Button>();
        private readonly Font _normalButtonFont;
        private readonly Font _selectedButtonFont;
        private Label _lblService;
        private Label _lblVirtual;
        private Label _lblLid;
        private Label _lblTarget;
        private Label _lblMessage;
        private Timer _timer;
        private Dictionary<string, string> _lastStatus = new Dictionary<string, string>();
        private string _lastSelectedKey;
        private string _pendingKey;
        private DateTime _pendingUntil = DateTime.MinValue;
        private DateTime _messageUntil = DateTime.MinValue;

        public ModeSwitcherForm()
        {
            _presets = new Preset[]
            {
                new Preset(3200, 1800, 144, "最高清晰度 · 16:9"),
                new Preset(2560, 1600, 144, "16:10 · 黑边更小（推荐）"),
                new Preset(2560, 1440, 144, "16:9 · 性能均衡"),
                new Preset(1920, 1080, 144, "16:9 · 最低负载")
            };
            _normalButtonFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Regular);
            _selectedButtonFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
            BuildUi();
            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += delegate { RefreshStatus(); };
            _timer.Start();
            RefreshStatus();
        }

        private void BuildUi()
        {
            Text = "Sunshine 分辨率切换";
            ClientSize = new Size(640, 620);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft YaHei UI", 10F);
            BackColor = Color.FromArgb(246, 247, 251);

            Label header = new Label();
            header.Text = "Sunshine 虚拟屏分辨率";
            header.Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold);
            header.ForeColor = Color.FromArgb(32, 40, 56);
            header.SetBounds(30, 18, 582, 38);
            Controls.Add(header);

            Label sub = new Label();
            sub.Text = "OPPO Pad 4 Pro · 合盖时使用虚拟屏，开盖自动隐藏";
            sub.Font = new Font("Microsoft YaHei UI", 9.5F);
            sub.ForeColor = Color.FromArgb(100, 110, 125);
            sub.SetBounds(32, 56, 582, 24);
            Controls.Add(sub);

            GroupBox statusGroup = new GroupBox();
            statusGroup.Text = "当前状态";
            statusGroup.Font = new Font("Microsoft YaHei UI", 9.5F);
            statusGroup.ForeColor = Color.FromArgb(50, 60, 75);
            statusGroup.SetBounds(28, 88, 584, 136);
            Controls.Add(statusGroup);

            _lblService = MakeStatusLabel(18, 26);
            _lblVirtual = MakeStatusLabel(18, 50);
            _lblLid = MakeStatusLabel(18, 74);
            _lblTarget = MakeStatusLabel(18, 98);
            statusGroup.Controls.Add(_lblService);
            statusGroup.Controls.Add(_lblVirtual);
            statusGroup.Controls.Add(_lblLid);
            statusGroup.Controls.Add(_lblTarget);

            Label choose = new Label();
            choose.Text = "选择分辨率（点击即保存；合盖状态下立即切换）";
            choose.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            choose.ForeColor = Color.FromArgb(50, 60, 75);
            choose.SetBounds(32, 236, 584, 26);
            Controls.Add(choose);

            int y = 266;
            foreach (Preset preset in _presets)
            {
                Button button = new Button();
                button.Tag = preset;
                button.Text = preset.Label + "\n" + preset.Description;
                button.TextAlign = ContentAlignment.MiddleLeft;
                button.Padding = new Padding(16, 0, 0, 0);
                button.Font = _normalButtonFont;
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderSize = 1;
                button.FlatAppearance.BorderColor = Color.FromArgb(205, 212, 222);
                button.BackColor = Color.White;
                button.ForeColor = Color.FromArgb(38, 48, 62);
                button.Cursor = Cursors.Hand;
                button.SetBounds(30, y, 580, 56);
                button.Click += Button_Click;
                Controls.Add(button);
                _buttons[preset.Key] = button;
                y += 64;
            }

            _lblMessage = new Label();
            _lblMessage.Text = DefaultMessage;
            _lblMessage.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            _lblMessage.ForeColor = Color.FromArgb(110, 118, 130);
            _lblMessage.SetBounds(32, y + 8, 580, 26);
            Controls.Add(_lblMessage);

            Label footer = new Label();
            footer.Text = FooterText;
            footer.Font = new Font("Microsoft YaHei UI", 9F);
            footer.ForeColor = Color.FromArgb(110, 118, 130);
            footer.SetBounds(32, y + 38, 580, 44);
            Controls.Add(footer);
        }

        private Label MakeStatusLabel(int x, int y)
        {
            Label label = new Label();
            label.AutoSize = true;
            label.Font = new Font("Microsoft YaHei UI", 9.5F);
            label.SetBounds(x, y, 540, 22);
            label.Text = "";
            return label;
        }

        private void Button_Click(object sender, EventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            Preset preset = button.Tag as Preset;
            if (preset == null) return;
            try
            {
                WriteModeFile(preset.Width + " " + preset.Height + " " + preset.Hertz + Environment.NewLine);
                _pendingKey = preset.Key;
                _pendingUntil = DateTime.Now.AddSeconds(4);
                _lblMessage.ForeColor = Color.FromArgb(20, 120, 85);
                _lblMessage.Text = "正在切换：" + preset.Label + " ...";
                RefreshStatus();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法写入模式配置:\r\n" + ex.Message, "切换失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void WriteModeFile(string content)
        {
            Exception lastError = null;
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.WriteAllText(ModePath, content, new UTF8Encoding(false));
                    return;
                }
                catch (IOException ex)
                {
                    lastError = ex;
                    System.Threading.Thread.Sleep(100);
                }
            }
            if (lastError != null) throw lastError;
        }

        private Dictionary<string, string> ReadStatus()
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(StatusPath)) return values;
                string[] lines = File.ReadAllLines(StatusPath);
                foreach (string line in lines)
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
            }
            catch
            {
            }
            return values;
        }

        private static string Get(Dictionary<string, string> values, string key, string fallback)
        {
            string value;
            if (values.TryGetValue(key, out value) && !String.IsNullOrEmpty(value)) return value;
            return fallback;
        }

        private void RefreshStatus()
        {
            Dictionary<string, string> status = ReadStatus();
            if (status.Count > 0)
            {
                _lastStatus = status;
            }
            else
            {
                status = _lastStatus;
            }

            if (status.Count == 0)
            {
                _lblService.Text = "SunshineService：未检测到 keeper 状态";
                _lblService.ForeColor = Color.FromArgb(180, 70, 50);
                _lblVirtual.Text = "虚拟屏：--";
                _lblVirtual.ForeColor = Color.FromArgb(100, 110, 125);
                _lblLid.Text = "合盖状态：--";
                _lblLid.ForeColor = Color.FromArgb(100, 110, 125);
                _lblTarget.Text = "当前目标：--";
                _lblTarget.ForeColor = Color.FromArgb(100, 110, 125);
                SetSelectedButton(null);
                return;
            }

            string service = Get(status, "service", "unknown");
            string state = Get(status, "state", "unknown");
            string mode = Get(status, "mode", "n/a");
            string target = Get(status, "target", "unknown");
            string lid = Get(status, "lid", "unknown");

            if (service == "running")
            {
                _lblService.Text = "SunshineService：运行中";
                _lblService.ForeColor = Color.FromArgb(20, 120, 85);
            }
            else if (service == "stopped" || service == "notfound")
            {
                _lblService.Text = "SunshineService：已停止";
                _lblService.ForeColor = Color.FromArgb(180, 70, 50);
            }
            else
            {
                _lblService.Text = "SunshineService：" + service;
                _lblService.ForeColor = Color.FromArgb(170, 110, 20);
            }

            if (state == "running")
            {
                _lblVirtual.Text = "虚拟屏：使用中  " + mode;
                _lblVirtual.ForeColor = Color.FromArgb(20, 120, 85);
            }
            else if (state == "idle")
            {
                _lblVirtual.Text = "虚拟屏：未创建（开盖或服务未运行）";
                _lblVirtual.ForeColor = Color.FromArgb(100, 110, 125);
            }
            else
            {
                _lblVirtual.Text = "虚拟屏：" + state;
                _lblVirtual.ForeColor = Color.FromArgb(170, 110, 20);
            }

            if (lid == "closed")
            {
                _lblLid.Text = "合盖状态：已合盖";
                _lblLid.ForeColor = Color.FromArgb(20, 120, 85);
            }
            else if (lid == "open")
            {
                _lblLid.Text = "合盖状态：已开盖";
                _lblLid.ForeColor = Color.FromArgb(100, 110, 125);
            }
            else
            {
                _lblLid.Text = "合盖状态：未知";
                _lblLid.ForeColor = Color.FromArgb(170, 110, 20);
            }

            _lblTarget.Text = "当前目标：" + target + "（点下方预设切换）";
            _lblTarget.ForeColor = Color.FromArgb(40, 50, 65);
            SetSelectedButton(target);

            if (_pendingKey != null)
            {
                if (String.Equals(target, _pendingKey, StringComparison.OrdinalIgnoreCase))
                {
                    if (state == "running")
                    {
                        SetMessage("已生效：" + PrettyMode(target), Color.FromArgb(20, 120, 85));
                    }
                    else
                    {
                        SetMessage("已保存：" + PrettyMode(target) + "（合盖后生效）", Color.FromArgb(20, 120, 85));
                    }
                    _pendingKey = null;
                    _pendingUntil = DateTime.MinValue;
                }
                else if (DateTime.Now > _pendingUntil)
                {
                    SetMessage("切换超时，请检查 keeper 任务是否正在运行", Color.FromArgb(180, 60, 45));
                    _pendingKey = null;
                    _pendingUntil = DateTime.MinValue;
                }
            }

            if (_messageUntil != DateTime.MinValue && DateTime.Now > _messageUntil)
            {
                _lblMessage.Text = DefaultMessage;
                _lblMessage.ForeColor = Color.FromArgb(110, 118, 130);
                _messageUntil = DateTime.MinValue;
            }
        }

        private void SetMessage(string text, Color color)
        {
            _lblMessage.Text = text;
            _lblMessage.ForeColor = color;
            _messageUntil = DateTime.Now.AddSeconds(6);
        }

        private static string PrettyMode(string key)
        {
            return key.Replace("x", "×").Replace("@", " @");
        }

        private void SetSelectedButton(string target)
        {
            if (!String.Equals(_lastSelectedKey, target, StringComparison.OrdinalIgnoreCase))
            {
                _lastSelectedKey = target;
                foreach (KeyValuePair<string, Button> pair in _buttons)
                {
                    bool selected = String.Equals(pair.Key, target, StringComparison.OrdinalIgnoreCase);
                    pair.Value.BackColor = selected ? Color.FromArgb(224, 245, 234) : Color.White;
                    pair.Value.FlatAppearance.BorderColor = selected ? Color.FromArgb(56, 160, 110) : Color.FromArgb(205, 212, 222);
                    pair.Value.Font = selected ? _selectedButtonFont : _normalButtonFont;
                }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer.Dispose();
            }
            base.OnFormClosed(e);
        }
    }
}
