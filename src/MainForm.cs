using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NexoraHive
{
    /// <summary>
    /// 主窗口：纯 WinForms 原生控件，无自绘、无嵌套壳。
    /// 对齐主流 AI 助手产品成分：会话管理 / 流式输出 / 简易 Markdown / 深度思考 / 联网搜索 /
    /// 模型选择 / 停止与重新生成 / 额度进度 / 明暗主题。
    /// 界面不展示任何服务器地址与传输细节。
    /// </summary>
    public class MainForm : Form
    {
        // ---------- 配色（明/暗两套，属性控制，控件仍为原生 Win32） ----------
        private static readonly Color D_BG     = Color.FromArgb(18, 18, 19);
        private static readonly Color D_PANEL  = Color.FromArgb(26, 26, 28);
        private static readonly Color D_TEXT   = Color.FromArgb(236, 236, 238);
        private static readonly Color D_SUB    = Color.FromArgb(150, 152, 160);
        private static readonly Color D_CODEBG = Color.FromArgb(32, 32, 36);
        private static readonly Color D_ACCENT = Color.FromArgb(108, 92, 231);

        private static readonly Color L_BG     = Color.White;
        private static readonly Color L_PANEL  = Color.FromArgb(245, 245, 247);
        private static readonly Color L_TEXT   = Color.FromArgb(26, 26, 30);
        private static readonly Color L_SUB    = Color.FromArgb(122, 124, 132);
        private static readonly Color L_CODEBG = Color.FromArgb(240, 241, 244);
        private static readonly Color L_ACCENT = Color.FromArgb(108, 92, 231);

        // ---------- 登录页单独一套浅色（纯白，不跟随主题） ----------
        private static readonly Color LG_BG     = Color.White;
        private static readonly Color LG_TEXT   = Color.FromArgb(24, 24, 28);
        private static readonly Color LG_SUB    = Color.FromArgb(112, 117, 126);
        private static readonly Color LG_LINE   = Color.FromArgb(222, 225, 230);
        private static readonly Color LG_ACCENT = Color.FromArgb(32, 96, 220);

        private static readonly string SessionPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Nexora Hive", "session.dat");

        private bool _dark = true;
        private Color C_BG     => _dark ? D_BG     : L_BG;
        private Color C_PANEL  => _dark ? D_PANEL  : L_PANEL;
        private Color C_TEXT   => _dark ? D_TEXT   : L_TEXT;
        private Color C_SUB    => _dark ? D_SUB    : L_SUB;
        private Color C_CODEBG => _dark ? D_CODEBG : L_CODEBG;
        private Color C_ACCENT => _dark ? D_ACCENT : L_ACCENT;

        // ---------- 控件 ----------
        private Panel _loginPanel;
        private PictureBox _logoBox;
        private TextBox _phoneBox, _userBox, _passBox, _pass2Box;
        private Button _loginBtn, _registerBtn;
        private Label _loginStatus;

        private Panel _toolBar;
        private Button _btnMainChat, _btnTheme;

        private Panel _chatPage;
        private SplitContainer _split;
        private Button _newConvBtn;
        private ListBox _convList;              // 数据模型（不可见）
        private FlowLayoutPanel _convRows;      // 实际绘制出来的会话行
        private readonly List<Panel> _convRowCtl = new List<Panel>();
        private ContextMenuStrip _convMenu;

        private Panel _rightWrap, _topBar, _inputPanel, _inputCard, _chatWrap;
        private Panel _emptyPanel;
        private Label _emptyTitle, _emptySub;
        private Label _brandLabel, _brandSub;
        private Label _hintLabel;
        private Button _themeBottom;
        private Button _btnProvider;     // 接口设置（官方 / 自备密钥）
        private ProviderSettings _prov;
        private ComboBox _modelBox;      // 快速 / 专家(深度思考) / 任务模式
        private Button _btnWeb;          // 联网搜索开关
        private Button _btnRegen;        // 重新生成
        private Button _btnCopy;         // 复制回答
        private Button _btnClear;        // 清空当前会话消息

        private RichTextBox _chatBox;
        private TextBox _inputBox;
        private Button _sendBtn;         // 发送 / 停止（流式时切换）

        private StatusStrip _statusBar;
        private ToolStripStatusLabel _statusConn, _statusUser, _statusNote;
        private ToolStripProgressBar _quotaBar;
        private ToolStripStatusLabel _statusQuota;

        private System.Windows.Forms.Timer _tick;
        private int _unreadNote;

        // ---------- 状态 ----------
        private readonly ApiClient _api = new ApiClient();
        private string _username = "";
        private CancellationTokenSource _cts;
        private bool _streaming;

        // ---------- 会话（本地多会话管理，conv_id 跟随切换） ----------
        private sealed class Conversation
        {
            public string Id;
            public string Title;
            public readonly List<Msg> Messages = new List<Msg>();
        }
        private struct Msg
        {
            public string Role;
            public string Content;
        }

        private readonly List<Conversation> _convs = new List<Conversation>();
        private int _curConv = -1;
        private int _convSeq = 1;


        public MainForm()
        {
            Text = "Nexora";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1080, 720);
            MinimumSize = new Size(860, 580);
            BackColor = C_BG;
            ForeColor = C_TEXT;
            Font = new Font("Microsoft YaHei UI", 9F);
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            BuildLoginPanel();
            _prov = ProviderStore.Load();
            BuildToolBar();
            BuildChatPage();
            BuildStatusBar();
            SetupTimers();
            if (!LoadConvs()) NewConversation(initial: true);
            ShowLogin(true);
            _ = RestoreSessionAsync();   // 本地有会话就直接进主界面
        }

        // ================= 登录面板（原生控件，不暴露任何服务器信息） =================
        private void BuildLoginPanel()
        {
            _loginPanel = new Panel { Dock = DockStyle.Fill, BackColor = LG_BG };

            var box = new GroupBox
            {
                Text = "登录 Nexora",
                Size = new Size(360, 400),
                Location = new Point(0, 0),
                ForeColor = LG_TEXT,
                BackColor = LG_BG,
            };

            _phoneBox = AddField(box, "手机号（注册必填）", 20, 40);
            _userBox  = AddField(box, "用户名或手机号", 20, 100);
            _passBox  = AddPassword(box, 20, 160);
            _pass2Box = AddPassword(box, 20, 220);
            _pass2Box.PlaceholderText = "确认密码（注册时填）";

            _loginBtn = new Button
            {
                Text = "登录",
                Location = new Point(20, 290),
                Size = new Size(150, 38),
                BackColor = LG_ACCENT,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
            };
            _loginBtn.FlatAppearance.BorderSize = 0;
            _loginBtn.Click += async (s, e) => await DoLogin();

            _registerBtn = new Button
            {
                Text = "注册",
                Location = new Point(190, 290),
                Size = new Size(150, 38),
                BackColor = LG_BG,
                ForeColor = LG_TEXT,
                FlatStyle = FlatStyle.Flat,
            };
            _registerBtn.FlatAppearance.BorderColor = LG_LINE;
            _registerBtn.Click += async (s, e) => await DoRegister();

            _loginStatus = new Label
            {
                Location = new Point(20, 340),
                Size = new Size(320, 44),
                ForeColor = LG_SUB,
                Text = "",
            };

            box.Controls.AddRange(new Control[] { _phoneBox, _userBox, _passBox, _pass2Box, _loginBtn, _registerBtn, _loginStatus });
            _loginPanel.Controls.Add(box);
            _loginPanel.Resize += (s, e) =>
            {
                box.Location = new Point((_loginPanel.Width - box.Width) / 2, (_loginPanel.Height - box.Height) / 2);
            };
            Controls.Add(_loginPanel);
        }

        /// <summary>启动时用本地保存的会话自动登录：关掉窗口再开不用重新输入。</summary>
        private async Task RestoreSessionAsync()
        {
            if (!_api.LoadSession(SessionPath))
            {
                ShowLogin(true);
                return;
            }
            try
            {
                var (code, st) = await _api.GetJsonAsync("/api/auth/status");
                if (code == 200 && st.ValueKind == JsonValueKind.Object &&
                    st.TryGetProperty("username", out var u) && u.ValueKind == JsonValueKind.String &&
                    u.GetString().Length > 0)
                {
                    _username = u.GetString();
                    SetUser(_username);
                    SetConn("已连接");
                    ShowLogin(false);
                    _ = TickAsync();
                    return;
                }
            }
            catch { }
            ShowLogin(true);
        }

        /// <summary>从嵌入资源加载 Logo（白底深蓝 NEXORA 断口字标）。失败返回 null，登录页仍可用。</summary>
        private static Image LoadLogoImage()
        {
            try
            {
                using var s = typeof(MainForm).Assembly.GetManifestResourceStream("NexoraHive.assets.logo.png");
                if (s == null) return null;
                var buf = new byte[s.Length];
                int off = 0, n;
                while (off < buf.Length && (n = s.Read(buf, off, buf.Length - off)) > 0) off += n;
                return Image.FromStream(new MemoryStream(buf));
            }
            catch
            {
                return null;
            }
        }

        private TextBox AddField(GroupBox box, string hint, int x, int y)
        {
            var label = new Label
            {
                Text = hint.Split('（')[0],
                Location = new Point(x, y - 18),
                AutoSize = true,
                ForeColor = LG_SUB,
                BackColor = LG_BG,
            };
            var tb = new TextBox
            {
                Location = new Point(x, y),
                Size = new Size(300, 28),
                BackColor = LG_BG,
                ForeColor = LG_TEXT,
                BorderStyle = BorderStyle.FixedSingle,
                PlaceholderText = hint,
            };
            box.Controls.Add(label);
            box.Controls.Add(tb);
            return tb;
        }

        private TextBox AddPassword(GroupBox box, int x, int y)
        {
            var label = new Label
            {
                Text = y == 160 ? "密码" : "",
                Location = new Point(x, y - 18),
                AutoSize = true,
                ForeColor = LG_SUB,
                BackColor = LG_BG,
            };
            var tb = new TextBox
            {
                Location = new Point(x, y),
                Size = new Size(300, 28),
                UseSystemPasswordChar = true,
                BackColor = LG_BG,
                ForeColor = LG_TEXT,
                BorderStyle = BorderStyle.FixedSingle,
                PlaceholderText = y == 160 ? "密码" : "",
            };
            box.Controls.Add(label);
            box.Controls.Add(tb);
            return tb;
        }

        private void ShowLogin(bool show)
        {
            _loginPanel.Visible = show;
            if (_toolBar != null) _toolBar.Visible = !show;
            _chatPage.Visible = !show;
            _statusBar.Visible = !show;
            if (!show)
            {
                _userBox.Text = "";
                _passBox.Text = "";
                _pass2Box.Text = "";
            }
        }

        // ================= 侧栏底部：明暗主题 =================
        private void BuildToolBar()
        {
            _themeBottom = new Button
            {
                Text = _dark ? "浅色外观" : "深色外观",
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = C_PANEL,
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 9F),
                Cursor = Cursors.Hand,
            };
            _themeBottom.FlatAppearance.BorderSize = 0;
            _themeBottom.Click += (s, e) => ToggleTheme();
            _btnMainChat = null;   // 单页应用，不再需要左侧 68px 图标栏
            _toolBar = null;
        }

        private Button ToolButton(string text, int index)
        {
            return new Button
            {
                Text = text,
                Location = new Point(4, 8 + index * 60),
                Size = new Size(60, 52),
                FlatStyle = FlatStyle.Flat,
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
            };
        }

        private void ShowPage(Panel page)
        {
            if (page != null) page.BringToFront();
        }

        // ================= 明暗主题切换 =================
        private void ToggleTheme()
        {
            _dark = !_dark;
            _btnTheme.Text = _dark ? "浅色" : "深色";
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            BackColor = C_BG;
            ForeColor = C_TEXT;
            if (_loginPanel != null) _loginPanel.BackColor = C_BG;
            if (_chatPage != null) _chatPage.BackColor = C_BG;
            if (_split != null)
            {
                _split.Panel1.BackColor = C_PANEL;
                _split.Panel2.BackColor = C_BG;
                _split.BackColor = _dark ? Color.FromArgb(40, 40, 44) : Color.FromArgb(228, 229, 234);
            }
            if (_newConvBtn != null)
            {
                _newConvBtn.BackColor = C_ACCENT;
                _newConvBtn.ForeColor = Color.White;
            }
            if (_brandLabel != null) _brandLabel.ForeColor = C_TEXT;
            if (_brandSub != null) _brandSub.ForeColor = C_SUB;
            if (_convList != null) { _convList.BackColor = C_PANEL; _convList.ForeColor = C_TEXT; }
            if (_convRows != null) { _convRows.BackColor = C_PANEL; HighlightConvRows(); }
            if (_chatBox != null) { _chatBox.BackColor = C_BG; _chatBox.ForeColor = C_TEXT; }
            if (_chatWrap != null) _chatWrap.BackColor = C_BG;
            if (_statusBar != null)
            {
                _statusBar.BackColor = C_PANEL;
                _statusBar.ForeColor = C_SUB;
                _statusConn.ForeColor = C_SUB;
                _statusUser.ForeColor = C_SUB;
                _statusQuota.ForeColor = C_SUB;
                _statusNote.ForeColor = C_SUB;
            }
            if (_modelBox != null) { _modelBox.BackColor = C_PANEL; _modelBox.ForeColor = C_TEXT; }
            if (_rightWrap != null) _rightWrap.BackColor = C_BG;
            if (_topBar != null) _topBar.BackColor = C_BG;
            if (_emptyPanel != null) _emptyPanel.BackColor = C_BG;
            if (_emptyTitle != null) _emptyTitle.ForeColor = C_TEXT;
            if (_emptySub != null) _emptySub.ForeColor = C_SUB;
            if (_inputPanel != null) _inputPanel.BackColor = C_BG;
            if (_inputCard != null) _inputCard.BackColor = C_PANEL;
            if (_hintLabel != null) _hintLabel.ForeColor = C_SUB;
            if (_btnWeb != null) Styled(_btnWeb);
            if (_btnRegen != null) Styled(_btnRegen);
            if (_btnCopy != null) Styled(_btnCopy);
            if (_btnClear != null) Styled(_btnClear);
            if (_themeBottom != null)
            {
                _themeBottom.BackColor = C_PANEL;
                _themeBottom.ForeColor = C_SUB;
                _themeBottom.Text = _dark ? "浅色外观" : "深色外观";
            }
            if (_inputBox != null) { _inputBox.BackColor = C_PANEL; _inputBox.ForeColor = C_TEXT; }
            if (_sendBtn != null) { _sendBtn.BackColor = C_ACCENT; _sendBtn.ForeColor = Color.White; }
            // 重渲染当前会话（保持 Markdown 着色）
            if (_chatBox != null && _chatBox.TextLength > 0)
            {
                string text = _chatBox.Text;
                _chatBox.Clear();
                AppendRaw(text);
            }
        }

        private void Styled(Button b)
        {
            b.BackColor = C_PANEL;
            b.ForeColor = C_TEXT;
            b.FlatAppearance.BorderColor = Color.FromArgb(80, 80, 88);
        }

        // ================= 主对话页（左侧会话栏 + 右侧对话） =================
        private void BuildChatPage()
        {
            _chatPage = new Panel { Dock = DockStyle.Fill, BackColor = C_BG };

            _split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterWidth = 1,
                BackColor = C_BG,
                Panel1MinSize = 220,
            };
            _split.Panel1.BackColor = C_PANEL;
            _split.Panel2.BackColor = C_BG;

            var sideTop = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = C_PANEL };
            _brandLabel = new Label
            {
                Text = "Nexora",
                Location = new Point(18, 16),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 16F, FontStyle.Bold),
                ForeColor = C_TEXT,
                BackColor = Color.Transparent,
            };
            _brandSub = new Label
            {
                Text = "AI 助手",
                Location = new Point(20, 48),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.5F),
                ForeColor = C_SUB,
                BackColor = Color.Transparent,
            };
            _newConvBtn = new Button
            {
                Text = "＋  新对话",
                Location = new Point(12, 66),
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                BackColor = C_ACCENT,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9F),
                Cursor = Cursors.Hand,
            };
            _newConvBtn.FlatAppearance.BorderSize = 0;
            _newConvBtn.Click += (s, e) => NewConversation();
            sideTop.Controls.Add(_brandLabel);
            sideTop.Controls.Add(_brandSub);
            sideTop.Controls.Add(_newConvBtn);
            sideTop.Resize += (s, e) => { _newConvBtn.Width = Math.Max(80, sideTop.Width - 24); };

            _convList = new ListBox
            {
                Visible = false,
                IntegralHeight = false,
                Font = new Font("Microsoft YaHei UI", 9.5F),
            };
            _convList.SelectedIndexChanged += (s, e) => { SwitchConversation(_convList.SelectedIndex); HighlightConvRows(); };

            _convRows = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = C_PANEL,
                Padding = new Padding(8, 8, 8, 0),
            };
            _convRows.Resize += (s, e) =>
            {
                int w = Math.Max(60, _convRows.ClientSize.Width - (_convRows.VerticalScroll.Visible ? 30 : 16));
                foreach (Control c in _convRows.Controls) c.Width = w;
            };

            _convMenu = new ContextMenuStrip();
            _convMenu.Items.Add("重命名", null, (s, e) => RenameConversation());
            _convMenu.Items.Add("删除", null, (s, e) => DeleteConversation());
            _convList.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right)
                {
                    int idx = _convList.IndexFromPoint(e.Location);
                    if (idx >= 0)
                    {
                        _convList.SelectedIndex = idx;
                        _convMenu.Show(_convList, e.Location);
                    }
                }
            };

            var sideBottom = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = C_PANEL };
            if (_themeBottom != null)
            {
                _themeBottom.Location = new Point(12, 6);
                _themeBottom.Size = new Size(96, 34);
                sideBottom.Controls.Add(_themeBottom);
            }

            _btnProvider = new Button
            {
                Text = "接口 · " + Providers.Find(_prov.ProviderId).Name,
                Location = new Point(114, 6),
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = C_PANEL,
                ForeColor = C_SUB,
                Font = new Font("Microsoft YaHei UI", 9F),
                Cursor = Cursors.Hand,
            };
            _btnProvider.FlatAppearance.BorderSize = 0;
            _btnProvider.Click += (s, e) => OpenProviderSettings();
            sideBottom.Controls.Add(_btnProvider);
            sideBottom.Resize += (s, e) =>
            {
                if (_themeBottom != null) _themeBottom.Width = 96;
                if (_btnProvider != null) _btnProvider.Width = Math.Max(80, sideBottom.ClientSize.Width - 126);
            };

            _split.Panel1.Controls.Add(_convRows);
            _split.Panel1.Controls.Add(sideTop);
            _split.Panel1.Controls.Add(sideBottom);

            var rightWrap = new Panel { Dock = DockStyle.Fill, BackColor = C_BG };
            _rightWrap = rightWrap;

            var topBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = C_BG };
            _topBar = topBar;
            _modelBox = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Microsoft YaHei UI", 9F),
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
                FlatStyle = FlatStyle.Flat,
            };
            _modelBox.Items.AddRange(new object[] { "快速模式", "专家模式" });
            _modelBox.SelectedIndex = 0;
            topBar.Controls.Add(_modelBox);

            _btnWeb = ToggleButton("联网搜索", false);
            _btnRegen = SmallButton("重新生成");
            _btnCopy = SmallButton("复制回答");
            _btnClear = SmallButton("清空对话");
            _btnRegen.Click += async (s, e) => await Regenerate();
            _btnCopy.Click += (s, e) => CopyLastAnswer();
            _btnClear.Click += (s, e) => ClearConversation();

            topBar.Resize += (s, e) => { _modelBox.Location = new Point(18, 11); _modelBox.Size = new Size(150, 28); };

            _chatBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = C_BG,
                ForeColor = C_TEXT,
                BorderStyle = BorderStyle.None,
                ScrollBars = RichTextBoxScrollBars.Vertical,
                DetectUrls = true,
                Font = new Font("Microsoft YaHei UI", 10F),
            };

            var inputPanel = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 96,
                BackColor = C_BG,
            };
            _inputPanel = inputPanel;
            _inputBox = new TextBox
            {
                Multiline = true,
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
                BorderStyle = BorderStyle.None,
                Font = new Font("Microsoft YaHei UI", 10.5F),
                PlaceholderText = "给 Nexora 发送消息…（Enter 发送，Shift+Enter 换行）",
            };
            _sendBtn = new Button
            {
                Text = "↑",
                BackColor = C_ACCENT,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
            };
            _sendBtn.FlatAppearance.BorderSize = 0;
            _sendBtn.Click += async (s, e) => await SendMessage();
            _inputBox.KeyDown += async (s, e) =>
            {
                if (e.KeyCode == Keys.Enter && !e.Shift)
                {
                    e.SuppressKeyPress = true;
                    await SendMessage();
                }
            };

            var hint = new Label
            {
                Text = "回答由 AI 生成，重要内容请核实。",
                ForeColor = C_SUB,
                AutoSize = true,
                BackColor = Color.Transparent,
            };
            _hintLabel = hint;
            inputPanel.Controls.Add(_inputBox);
            inputPanel.Controls.Add(_sendBtn);
            inputPanel.Controls.Add(hint);
            inputPanel.Resize += (s, e) =>
            {
                _inputBox.Location = new Point(12, 10);
                _inputBox.Size = new Size(inputPanel.Width - 84, inputPanel.Height - 32);
                _sendBtn.Location = new Point(inputPanel.Width - 62, 10);
                _sendBtn.Size = new Size(46, inputPanel.Height - 32);
                hint.Location = new Point(14, inputPanel.Height - 20);
            };

            rightWrap.Controls.Add(_chatBox);
            rightWrap.Controls.Add(inputPanel);
            rightWrap.Controls.Add(topBar);
            _split.Panel2.Controls.Add(rightWrap);

            var fitSplit = new Action(() =>
            {
                try
                {
                    if (_split.Width < 700) return;
                    if (_split.SplitterDistance != 240) _split.SplitterDistance = 240;
                    if (_split.Panel2MinSize != 380) _split.Panel2MinSize = 380;
                }
                catch { }
            });
            _chatPage.Resize += (s, e) => fitSplit();

            _chatPage.Controls.Add(_split);
            Controls.Add(_chatPage);
        }

        /// <summary>把控件裁成圆角矩形（纯原生 Region，不引入自绘）。</summary>
        private void RoundRegion(Control c, int radius)
        {
            // 保留接口，实际不使用 Region：部分机器上给原生控件设 Region 会触发访问冲突
        }

        /// <summary>空白态只在当前会话没有任何消息时显示。</summary>
        private void UpdateEmptyState()
        {
            // 无独立空白态面板，保持极简
        }
        private Button ToggleButton(string text, bool on)
        {
            var b = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
                Tag = on,
            };
            b.FlatAppearance.BorderColor = on ? C_ACCENT : Color.FromArgb(80, 80, 88);
            b.FlatAppearance.BorderSize = 1;
            b.Click += (s, e) =>
            {
                bool v = !(bool)b.Tag;
                b.Tag = v;
                b.FlatAppearance.BorderColor = v ? C_ACCENT : Color.FromArgb(80, 80, 88);
                b.ForeColor = v ? C_ACCENT : C_TEXT;
            };
            return b;
        }

        private Button SmallButton(string text)
        {
            return new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
            };
        }

        // ================= 状态栏（含额度进度条） =================
        private void BuildStatusBar()
        {
            _statusBar = new StatusStrip { BackColor = C_PANEL, ForeColor = C_SUB, SizingGrip = false };
            _statusConn  = new ToolStripStatusLabel("未连接");
            _statusUser  = new ToolStripStatusLabel("");
            _statusQuota = new ToolStripStatusLabel("");
            _quotaBar    = new ToolStripProgressBar { Width = 120, Maximum = 100, Minimum = 0, Value = 0 };
            _statusNote  = new ToolStripStatusLabel("");
            _statusBar.Items.AddRange(new ToolStripItem[] { _statusConn, _statusUser, _statusQuota, _quotaBar, _statusNote });
            Controls.Add(_statusBar);
        }

        // ================= 定时任务：云控检查、版本检查、额度、通知轮询 =================
        private void SetupTimers()
        {
            _tick = new System.Windows.Forms.Timer { Interval = CloudConfig.PollIntervalMs };
            _tick.Tick += async (s, e) => await TickAsync();
            Shown += async (s, e) =>
            {
                await CloudCheckAsync();
                _tick.Start();
                await TickAsync();
            };
        }

        /// <summary>启动时云控：拉下发配置 + 版本检查。blocked/强制更新 → 弹窗并引导下载新版。</summary>
        private async Task CloudCheckAsync()
        {
            try
            {
                var (configOk, status, message) = await _api.CheckCloudAsync();
                _tick.Interval = CloudConfig.PollIntervalMs;
                if (status == "blocked" || CloudConfig.ForceUpdate)
                {
                    // 不再直接把用户甩到浏览器：下载、校验、启动三步在本进程内闭环，
                    // 拿不到通过校验的安装包就不放行。
                    using var form = new UpdateForm(
                        CloudConfig.LatestVersion,
                        string.IsNullOrWhiteSpace(message) ? "当前版本已停止支持。" : message,
                        CloudConfig.LatestSha256,
                        CloudConfig.LatestSize);
                    form.ShowDialog(this);
                    Close();
                    return;
                }
                if (status == "deprecated")
                {
                    MessageBox.Show(
                        "当前版本即将停止支持，建议尽快更新到 " + CloudConfig.LatestVersion + "。",
                        "Nexora - 更新提醒",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch
            {
                // 网络不可用时不阻塞启动
            }
        }

        private async Task TickAsync()
        {
            if (_loginPanel.Visible) return; // 未登录不轮询
            try
            {
                var (c1, st) = await _api.GetJsonAsync("/api/auth/status");
                if (c1 != 200)
                {
                    SetConn("会话过期，请重新登录");
                    ShowLogin(true);
                    return;
                }
                if (st.ValueKind == JsonValueKind.Object && st.TryGetProperty("username", out var u) && u.ValueKind == JsonValueKind.String)
                    SetUser(u.GetString());

                var (c2, usage) = await _api.GetJsonAsync("/api/usage");
                if (c2 == 200 && usage.ValueKind == JsonValueKind.Object)
                {
                    if (usage.TryGetProperty("remaining", out var rem) && rem.ValueKind == JsonValueKind.Number)
                    {
                        long remain = rem.GetInt64();
                        _statusQuota.Text = "额度 " + remain;
                        if (usage.TryGetProperty("total", out var tot) && tot.ValueKind == JsonValueKind.Number)
                        {
                            long total = tot.GetInt64();
                            _quotaBar.Maximum = total > 0 ? (int)Math.Max(1, total) : 100;
                            _quotaBar.Value = (int)Math.Clamp(remain, 0, _quotaBar.Maximum);
                        }
                    }
                }

                var (c3, notes) = await _api.GetJsonAsync("/api/notifications");
                if (c3 == 200 && notes.ValueKind == JsonValueKind.Array)
                {
                    int unread = 0;
                    foreach (var n in notes.EnumerateArray())
                    {
                        if (n.ValueKind == JsonValueKind.Object &&
                            n.TryGetProperty("read", out var r) &&
                            (!r.GetBoolean()))
                            unread++;
                    }
                    _unreadNote = unread;
                    _statusNote.Text = unread > 0 ? $"未读通知 {unread} 条" : "";
                }
            }
            catch
            {
                // 网络抖动时静默，下一轮重试
            }
        }

        // ================= 会话管理 =================
        private void NewConversation(bool initial = false)
        {
            _convs.Add(new Conversation
            {
                Id = "conv_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Title = initial ? "默认对话" : "新对话 " + (_convSeq++),
            });
            _convList.Items.Add(_convs[^1].Title);
            RefreshConvRows();
            _convList.SelectedIndex = _convs.Count - 1;
            if (!initial) SetConn("就绪");
            SaveConvs();
        }

        private void RefreshConvRows()
        {
            if (_convRows == null) return;
            _convRows.SuspendLayout();
            _convRows.Controls.Clear();
            _convRowCtl.Clear();
            int w = Math.Max(60, _convRows.ClientSize.Width - (_convRows.VerticalScroll.Visible ? 22 : 6));
            for (int i = 0; i < _convList.Items.Count; i++)
            {
                int idx = i;
                var row = new Panel
                {
                    Height = 34,
                    Width = w,
                    BackColor = C_PANEL,
                    Margin = new Padding(0, 0, 0, 2),
                    Cursor = Cursors.Hand,
                };
                var lb = new Label
                {
                    Text = _convList.Items[i]?.ToString() ?? "",
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Padding = new Padding(12, 0, 6, 0),
                    AutoEllipsis = true,
                    BackColor = Color.Transparent,
                    ForeColor = C_SUB,
                    Font = new Font("Microsoft YaHei UI", 9.5F),
                    Cursor = Cursors.Hand,
                };
                row.Controls.Add(lb);
                EventHandler pick = (s, e) => { _convList.SelectedIndex = idx; };
                row.Click += pick;
                lb.Click += pick;
                MouseEventHandler menu = (s, e) =>
                {
                    if (e.Button == MouseButtons.Right)
                    {
                        _convList.SelectedIndex = idx;
                        _convMenu.Show(Cursor.Position);
                    }
                };
                row.MouseUp += menu;
                lb.MouseUp += menu;
                _convRows.Controls.Add(row);
                _convRowCtl.Add(row);
            }
            HighlightConvRows();
            _convRows.ResumeLayout();
        }

        private void HighlightConvRows()
        {
            Color selBg = _dark ? Color.FromArgb(46, 46, 54) : Color.FromArgb(222, 224, 230);
            for (int i = 0; i < _convRowCtl.Count; i++)
            {
                bool sel = i == _convList.SelectedIndex;
                _convRowCtl[i].BackColor = sel ? selBg : C_PANEL;
                var lb = _convRowCtl[i].Controls.Count > 0 ? _convRowCtl[i].Controls[0] as Label : null;
                if (lb != null) lb.ForeColor = sel ? C_TEXT : C_SUB;
            }
        }

        private void SwitchConversation(int idx)
        {
            if (idx < 0 || idx >= _convs.Count || idx == _curConv) return;
            if (_curConv >= 0 && _curConv < _convs.Count)
            {
                _convs[_curConv].Title = _convList.Items[_curConv].ToString();
            }
            _curConv = idx;
            RenderMessages();
            SetConn("就绪");
        }

        private void RenameConversation()
        {
            int idx = _convList.SelectedIndex;
            if (idx < 0) return;
            string cur = _convList.Items[idx].ToString();
            using var f = new Form
            {
                Text = "重命名会话",
                StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(320, 110),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
            };
            var tb = new TextBox
            {
                Text = cur,
                Location = new Point(12, 12),
                Width = 296,
                BackColor = C_BG,
                ForeColor = C_TEXT,
            };
            var ok = new Button
            {
                Text = "确定",
                DialogResult = DialogResult.OK,
                Location = new Point(140, 48),
                Size = new Size(80, 30),
                BackColor = C_ACCENT,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
            };
            ok.FlatAppearance.BorderSize = 0;
            var cancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel,
                Location = new Point(228, 48),
                Size = new Size(80, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = C_PANEL,
                ForeColor = C_TEXT,
            };
            f.Controls.AddRange(new Control[] { tb, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            if (f.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(tb.Text))
            {
                _convList.Items[idx] = tb.Text.Trim();
                _convs[idx].Title = tb.Text.Trim();
                RefreshConvRows();
                SaveConvs();
            }
        }

        private void DeleteConversation()
        {
            int idx = _convList.SelectedIndex;
            if (idx < 0) return;
            _convs.RemoveAt(idx);
            _convList.Items.RemoveAt(idx);
            RefreshConvRows();
            SaveConvs();
            if (_convs.Count == 0)
            {
                NewConversation(initial: true);
                return;
            }
            if (idx == _curConv)
            {
                _curConv = -1;
                SwitchConversation(Math.Min(idx, _convs.Count - 1));
            }
            else if (idx < _curConv)
            {
                _curConv--;
            }
        }

        private void ClearConversation()
        {
            if (_curConv < 0 || _curConv >= _convs.Count) return;
            _convs[_curConv].Messages.Clear();
            _chatBox.Clear();
            SaveConvs();
            UpdateEmptyState();
        }

        // ---------- 本地持久化（关掉客户端再打开，会话和聊天记录都还在） ----------
        private static readonly JsonSerializerOptions JsonOpt = new JsonSerializerOptions { IncludeFields = true };

        private static string ConvStorePath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexoraHive");
            return Path.Combine(dir, "conversations.json");
        }

        private void SaveConvs()
        {
            try
            {
                string path = ConvStorePath();
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var arr = new List<object>();
                foreach (var c in _convs)
                    arr.Add(new
                    {
                        c.Id,
                        c.Title,
                        Messages = c.Messages.Select(m => new { m.Role, m.Content }).ToList(),
                    });
                File.WriteAllText(path, JsonSerializer.Serialize(arr, JsonOpt));
            }
            catch
            {
                // 落盘失败不影响正常对话
            }
        }

        private bool LoadConvs()
        {
            try
            {
                string path = ConvStorePath();
                if (!File.Exists(path)) return false;
                string json = File.ReadAllText(path);
                var rows = JsonSerializer.Deserialize<List<ConvDto>>(json, JsonOpt);
                if (rows == null || rows.Count == 0) return false;
                foreach (var r in rows)
                {
                    var c = new Conversation { Id = string.IsNullOrEmpty(r.Id) ? "conv_" + Guid.NewGuid().ToString("N").Substring(0, 8) : r.Id, Title = string.IsNullOrEmpty(r.Title) ? "对话" : r.Title };
                    if (r.Messages != null)
                        foreach (var m in r.Messages) c.Messages.Add(new Msg { Role = m.Role, Content = m.Content });
                    _convs.Add(c);
                    _convList.Items.Add(c.Title);
                }
                _convSeq = _convs.Count + 1;
                RefreshConvRows();
                _convList.SelectedIndex = 0;
                return true;
            }
            catch
            {
                _convs.Clear();
                _convList.Items.Clear();
                return false;
            }
        }

        private sealed class ConvDto
        {
            public string Id { get; set; }
            public string Title { get; set; }
            public List<Msg> Messages { get; set; }
        }

        private void RenderMessages()
        {
            _chatBox.Clear();
            if (_curConv >= 0 && _curConv < _convs.Count)
            {
                foreach (var m in _convs[_curConv].Messages)
                {
                    AppendChat(m.Role == "user" ? "你" : "Nexora", m.Content);
                }
            }
            UpdateEmptyState();
        }

        // ================= 登录 / 注册 =================
        private async Task DoLogin()
        {
            string u = _userBox.Text.Trim();
            string p = _passBox.Text;
            if (u.Length == 0 || p.Length == 0)
            {
                _loginStatus.Text = "请填写用户名（或手机号）和密码";
                return;
            }
            _loginBtn.Enabled = false;
            _loginStatus.Text = "登录中…";
            try
            {
                // identifier 兼容手机号与用户名；username 保留给旧版服务端。
                var (code, data) = await _api.PostJsonAsync("/api/auth/login", new { identifier = u, username = u, password = p });
                if (code == 200 && data.ValueKind == JsonValueKind.Object &&
                    data.TryGetProperty("ok", out var ok) && ok.GetBoolean())
                {
                    _username = u;
                    _api.SaveSession(SessionPath);   // 记住登录
                    SetUser(u);
                    SetConn("已连接");
                    ShowLogin(false);
                    _ = TickAsync();
                }
                else
                {
                    string err = "登录失败";
                    if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                        err = e.GetString();
                    _loginStatus.Text = err;
                }
            }
            catch (Exception ex)
            {
                _loginStatus.Text = "网络错误：" + ex.Message;
            }
            finally
            {
                _loginBtn.Enabled = true;
            }
        }

        private async Task DoRegister()
        {
            string phone = _phoneBox.Text.Trim();
            string u = _userBox.Text.Trim();
            string p = _passBox.Text;
            string p2 = _pass2Box.Text;
            if (u.Length == 0 || p.Length == 0)
            {
                _loginStatus.Text = "注册需要用户名和密码";
                return;
            }
            if (!System.Text.RegularExpressions.Regex.IsMatch(phone, @"^1\d{10}$"))
            {
                _loginStatus.Text = "请填 11 位手机号，一个手机号只能注册一个账号";
                return;
            }
            if (u.Length < 2)
            {
                _loginStatus.Text = "用户名至少 2 个字";
                return;
            }
            if (p != p2)
            {
                _loginStatus.Text = "两次密码不一致";
                return;
            }
            _registerBtn.Enabled = false;
            _loginStatus.Text = "注册中…";
            try
            {
                var (code, data) = await _api.PostJsonAsync("/api/auth/register", new
                {
                    phone = phone,
                    username = u,
                    password = p,
                    password2 = p2,
                    agreed = true,
                    avatar = "0",
                    client_version = Endpoint.AppVersion,
                });
                if (code == 200 && data.ValueKind == JsonValueKind.Object &&
                    data.TryGetProperty("ok", out var ok) && ok.GetBoolean())
                {
                    _loginStatus.Text = "注册成功，正在自动登录…";
                    await DoLogin();
                }
                else
                {
                    string err = "注册失败";
                    if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                        err = e.GetString();
                    _loginStatus.Text = err;
                }
            }
            catch (Exception ex)
            {
                _loginStatus.Text = "网络错误：" + ex.Message;
            }
            finally
            {
                _registerBtn.Enabled = true;
            }
        }

        // ================= 对话 =================
        private bool ThinkOn => _modelBox.SelectedIndex >= 1;   // 专家/任务模式 = 深度思考
        private bool TaskMode => _modelBox.SelectedIndex == 2;
        private bool WebOn => _btnWeb.Tag != null && (bool)_btnWeb.Tag;

        private async Task SendMessage()
        {
            if (_streaming) { _cts?.Cancel(); return; } // 流式时按钮变为“停止”
            string text = _inputBox.Text.Trim();
            if (text.Length == 0) return;
            _inputBox.Clear();

            if (_curConv < 0 || _curConv >= _convs.Count) NewConversation(initial: true);
            var conv = _convs[_curConv];
            conv.Messages.Add(new Msg { Role = "user", Content = text });
            AppendChat("你", text);
            UpdateEmptyState();

            _streaming = true;
            _sendBtn.Text = "■";
            SetConn(ThinkOn ? "深度思考中…" : "生成中…");
            _cts = new CancellationTokenSource();

            var sb = new StringBuilder();
            AppendChatRaw("Nexora：");
            try
            {
                await foreach (var piece in StreamChatAsync(conv, _cts.Token))
                {
                    if (piece.StartsWith("[ERR]"))
                    {
                        AppendChatRaw("\n[服务端错误] " + piece.Substring(5) + "\n");
                        break;
                    }
                    sb.Append(piece);
                    AppendRaw(piece);
                }
                if (sb.Length > 0)
                {
                    conv.Messages.Add(new Msg { Role = "assistant", Content = sb.ToString() });
                }
                AppendRaw("\n\n");
                SetConn("已连接");
            }
            catch (OperationCanceledException)
            {
                if (sb.Length > 0) conv.Messages.Add(new Msg { Role = "assistant", Content = sb.ToString() });
                AppendRaw("\n[已停止]\n\n");
                SetConn("已连接");
            }
            catch (Exception ex)
            {
                AppendRaw("\n[网络错误] " + ex.Message + "\n\n");
                SetConn("连接中断");
            }
            finally
            {
                _streaming = false;
                _sendBtn.Text = "↑";
                _cts?.Dispose();
                _cts = null;
                SaveConvs();
                UpdateEmptyState();
            }
        }

        private async Task Regenerate()
        {
            if (_streaming) return;
            if (_curConv < 0 || _curConv >= _convs.Count) return;
            var conv = _convs[_curConv];
            if (conv.Messages.Count == 0) return;
            // 去掉最后一条 AI 回答，重发当前消息序列
            if (conv.Messages[^1].Role == "assistant") conv.Messages.RemoveAt(conv.Messages.Count - 1);
            if (conv.Messages.Count == 0) return;
            RenderMessages();

            _streaming = true;
            _sendBtn.Text = "■";
            SetConn(ThinkOn ? "深度思考中…" : "生成中…");
            _cts = new CancellationTokenSource();

            var sb = new StringBuilder();
            AppendChatRaw("Nexora：");
            try
            {
                await foreach (var piece in StreamChatAsync(conv, _cts.Token))
                {
                    if (piece.StartsWith("[ERR]"))
                    {
                        AppendChatRaw("\n[服务端错误] " + piece.Substring(5) + "\n");
                        break;
                    }
                    sb.Append(piece);
                    AppendRaw(piece);
                }
                if (sb.Length > 0) conv.Messages.Add(new Msg { Role = "assistant", Content = sb.ToString() });
                AppendRaw("\n\n");
                SetConn("已连接");
            }
            catch (OperationCanceledException)
            {
                AppendRaw("\n[已停止]\n\n");
                SetConn("已连接");
            }
            catch (Exception ex)
            {
                AppendRaw("\n[网络错误] " + ex.Message + "\n\n");
                SetConn("连接中断");
            }
            finally
            {
                _streaming = false;
                _sendBtn.Text = "↑";
                _cts?.Dispose();
                _cts = null;
                SaveConvs();
            }
        }

        // ================= 接口选择 =================
        private void OpenProviderSettings()
        {
            using var dlg = new ProviderForm(_prov, _dark);
            if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Result != null)
            {
                _prov = dlg.Result;
                ProviderStore.Save(_prov);
                var p = Providers.Find(_prov.ProviderId);
                if (_btnProvider != null) _btnProvider.Text = "接口 · " + p.Name;
                SetConn(p.Kind == ProviderKind.Official ? "已连接" : "接口 · " + p.Name);
            }
        }

        /// <summary>
        /// 按当前接口取流：官方走账号额度；第三方与自定义走用户自己的密钥和地址，
        /// 请求从本机直发，不经过 Nexora 的服务器。
        /// </summary>
        private async IAsyncEnumerable<string> StreamChatAsync(
            Conversation conv,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            var p = Providers.Find(_prov == null ? "nexora" : _prov.ProviderId);

            if (p.Kind == ProviderKind.Official)
            {
                var payload = new
                {
                    messages = conv.Messages.ConvertAll(m => new { role = m.Role, content = m.Content }),
                    model = "",
                    conv_id = conv.Id,
                    work_mode = false,
                    think = ThinkOn,
                    task_mode = TaskMode,
                    web_search = WebOn,
                };
                await foreach (var piece in _api.ChatStreamAsync(payload, ct))
                    yield return piece;
                yield break;
            }

            var profile = new ProviderProfile
            {
                Id = p.Id,
                Name = p.Name,
                Kind = p.Kind,
                BaseUrl = (p.Editable && !string.IsNullOrWhiteSpace(_prov.BaseUrl)) ? _prov.BaseUrl : p.BaseUrl,
                AuthStyle = p.AuthStyle,
                ChatPath = p.ChatPath,
                ModelHint = p.ModelHint,
                DefaultModel = p.DefaultModel,
                Editable = p.Editable,
            };

            var msgs = new List<(string role, string content)>(conv.Messages.Count);
            foreach (var m in conv.Messages) msgs.Add((m.Role, m.Content));

            using var client = new ProviderChatClient();
            await foreach (var piece in client.StreamAsync(profile, _prov.ApiKey, _prov.Model, msgs, ct))
                yield return piece;
        }

        private void CopyLastAnswer()
        {
            if (_curConv < 0 || _curConv >= _convs.Count) return;
            var conv = _convs[_curConv];
            for (int i = conv.Messages.Count - 1; i >= 0; i--)
            {
                if (conv.Messages[i].Role == "assistant")
                {
                    Clipboard.SetText(conv.Messages[i].Content);
                    SetConn("已复制回答");
                    return;
                }
            }
            SetConn("暂无回答可复制");
        }

        // ================= 简易 Markdown 渲染（原生 RichTextBox，无自绘） =================
        private void AppendChat(string who, string content)
        {
            AppendChatRaw(who + "：");
            AppendRaw(content + "\n\n");
        }

        private void AppendChatRaw(string text)
        {
            _chatBox.SelectionStart = _chatBox.TextLength;
            _chatBox.SelectionColor = C_ACCENT;
            _chatBox.SelectionFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            _chatBox.AppendText(text);
            _chatBox.SelectionColor = C_TEXT;
            _chatBox.SelectionFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
        }

        /// <summary>增量渲染：识别 ``` 代码块与行内 `code`，代码用等宽字体 + 底色。</summary>
        private void AppendRaw(string text)
        {
            _chatBox.SelectionStart = _chatBox.TextLength;
            _chatBox.SelectionColor = C_TEXT;
            _chatBox.SelectionFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);

            if (!text.Contains("`"))
            {
                _chatBox.AppendText(text);
                _chatBox.ScrollToCaret();
                return;
            }

            // 简易扫描：``` 围栏代码块整体着色
            int i = 0;
            var sb = new StringBuilder();
            while (i < text.Length)
            {
                int fence = text.IndexOf("```", i, StringComparison.Ordinal);
                if (fence < 0)
                {
                    sb.Append(text.Substring(i));
                    break;
                }
                // 前段普通文本（含行内 `code` 简化处理：等宽字体）
                AppendInline(text.Substring(i, fence - i));
                int end = text.IndexOf("```", fence + 3, StringComparison.Ordinal);
                if (end < 0)
                {
                    AppendCodeBlock(text.Substring(fence));
                    break;
                }
                string code = text.Substring(fence + 3, end - fence - 3).Trim('\r', '\n');
                AppendCodeBlock(code);
                i = end + 3;
            }
            if (sb.Length > 0) _chatBox.AppendText(sb.ToString());
            _chatBox.ScrollToCaret();
        }

        private void AppendInline(string text)
        {
            _chatBox.SelectionColor = C_TEXT;
            _chatBox.SelectionFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
            _chatBox.AppendText(text);
        }

        private void AppendCodeBlock(string code)
        {
            _chatBox.SelectionStart = _chatBox.TextLength;
            _chatBox.SelectionBackColor = C_CODEBG;
            _chatBox.SelectionColor = _dark ? Color.FromArgb(210, 225, 250) : Color.FromArgb(40, 60, 110);
            _chatBox.SelectionFont = new Font("Consolas", 9.5F, FontStyle.Regular);
            _chatBox.AppendText("\n" + code + "\n");
            _chatBox.SelectionBackColor = C_BG;
            _chatBox.SelectionColor = C_TEXT;
            _chatBox.SelectionFont = new Font("Microsoft YaHei UI", 10F, FontStyle.Regular);
        }

        private void SetConn(string text) => _statusConn.Text = text;
        private void SetUser(string user) => _statusUser.Text = "账号：" + user;

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cts?.Cancel();
            _tick?.Stop();
            _api.Dispose();
            base.OnFormClosing(e);
        }
    }
}





