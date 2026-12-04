using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NexoraHive
{
    /// <summary>
    /// 强制更新窗口：只有一个出口——拿到通过校验的最新安装包。
    /// 校验不过就重下，不提供“仍然使用旧版”的按钮。
    /// </summary>
    internal sealed class UpdateForm : Form
    {
        private readonly string _latest;
        private readonly string _reason;
        private readonly string _sha256;
        private readonly long _size;

        private Label _title;
        private Label _detail;
        private Label _status;
        private ProgressBar _bar;
        private Button _go;
        private Button _quit;

        private int _attempts;
        private bool _busy;

        public UpdateForm(string latest, string reason, string sha256, long size)
        {
            _latest = string.IsNullOrWhiteSpace(latest) ? "最新版本" : latest;
            _reason = reason ?? "";
            _sha256 = sha256 ?? "";
            _size = size;

            BuildUi();
        }

        private void BuildUi()
        {
            Text = "Nexora - 版本已停止使用";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(470, 250);
            BackColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9f);

            _title = new Label
            {
                Text = "当前版本已停止使用",
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                ForeColor = Color.FromArgb(26, 26, 30),
                Location = new Point(24, 22),
                AutoSize = true
            };
            Controls.Add(_title);

            _detail = new Label
            {
                Text = _reason + "\n\n需要更新到 " + _latest + " 才能继续使用。",
                ForeColor = Color.FromArgb(90, 92, 100),
                Location = new Point(26, 62),
                Size = new Size(418, 56)
            };
            Controls.Add(_detail);

            _status = new Label
            {
                Text = string.IsNullOrWhiteSpace(_sha256)
                    ? "服务端未下发校验信息，只能前往官网手动下载。"
                    : "下载后会逐字节校验，任何不符都会中止。",
                ForeColor = Color.FromArgb(130, 132, 140),
                Location = new Point(26, 122),
                Size = new Size(418, 40)
            };
            Controls.Add(_status);

            _bar = new ProgressBar
            {
                Location = new Point(26, 168),
                Size = new Size(418, 6),
                Style = ProgressBarStyle.Continuous,
                Visible = false
            };
            Controls.Add(_bar);

            _go = new Button
            {
                Text = string.IsNullOrWhiteSpace(_sha256) ? "打开官网下载" : "下载并校验",
                Location = new Point(248, 194),
                Size = new Size(120, 34),
                FlatStyle = FlatStyle.System
            };
            _go.Click += async (s, e) => await GoAsync();
            Controls.Add(_go);

            _quit = new Button
            {
                Text = "退出",
                Location = new Point(376, 194),
                Size = new Size(68, 34),
                FlatStyle = FlatStyle.System,
                DialogResult = DialogResult.Cancel
            };
            Controls.Add(_quit);

            AcceptButton = _go;
            CancelButton = _quit;
        }

        private async Task GoAsync()
        {
            if (_busy) return;

            // 服务端没给哈希时，只能引导去官网，且不做任何“已验证”的暗示
            if (string.IsNullOrWhiteSpace(_sha256))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(CloudConfig.DownloadUrl)
                    {
                        UseShellExecute = true
                    });
                }
                catch { }
                return;
            }

            _busy = true;
            _go.Enabled = false;
            _quit.Enabled = false;
            _bar.Visible = true;
            _bar.Value = 0;
            _status.ForeColor = Color.FromArgb(130, 132, 140);
            _status.Text = "正在下载…";

            var progress = new Progress<int>(p =>
            {
                if (p < 0) p = 0;
                if (p > 100) p = 100;
                _bar.Value = p;
                _status.Text = "正在下载 " + p + "%";
            });

            UpdateFetchResult result;
            try
            {
                result = await UpdateService.FetchAsync(
                    CloudConfig.DownloadUrl, _sha256, _size, progress, CancellationToken.None);
            }
            catch (Exception ex)
            {
                result = new UpdateFetchResult { Ok = false, Reason = "下载异常：" + ex.Message };
            }

            _bar.Visible = false;
            _attempts++;

            if (!result.Ok)
            {
                _status.ForeColor = Color.FromArgb(196, 62, 62);
                _status.Text = _attempts >= 2
                    ? "连续两次校验失败，已停止自动下载。请到官网核对后再试。"
                    : "校验未通过，文件已删除。";
                _go.Text = "重新下载";
                _go.Enabled = true;
                _quit.Enabled = true;
                _busy = false;

                MessageBox.Show(this,
                    result.Reason + "\n\n文件已删除，未执行任何安装操作。",
                    "Nexora - 校验失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);

                if (_attempts >= 2) _go.Enabled = false;
                return;
            }

            _status.ForeColor = Color.FromArgb(40, 140, 90);
            _status.Text = result.Unsigned
                ? "哈希校验通过（安装包未做数字签名）"
                : "哈希与数字签名均校验通过";

            bool launched = UpdateService.LaunchInstaller(result.FilePath);
            if (!launched)
            {
                _status.ForeColor = Color.FromArgb(196, 62, 62);
                _status.Text = "校验已通过，但安装程序启动失败：" + result.FilePath;
                _go.Text = "重新下载";
                _go.Enabled = true;
                _quit.Enabled = true;
                _busy = false;
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
