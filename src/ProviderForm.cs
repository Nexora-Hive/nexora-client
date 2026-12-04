using System;
using System.Drawing;
using System.Windows.Forms;

namespace NexoraHive
{
    /// <summary>
    /// 接口设置：选一家服务、填自己的密钥。原生控件，无自绘。
    /// </summary>
    public sealed class ProviderForm : Form
    {
        private readonly ComboBox _provider = new ComboBox();
        private readonly TextBox _url = new TextBox();
        private readonly TextBox _model = new TextBox();
        private readonly TextBox _key = new TextBox();
        private readonly Label _note = new Label();
        private readonly Button _ok = new Button();
        private readonly Button _cancel = new Button();

        private readonly bool _dark;
        private Color BG => _dark ? Color.FromArgb(26, 26, 28) : Color.White;
        private Color FG => _dark ? Color.FromArgb(236, 236, 238) : Color.FromArgb(26, 26, 30);
        private Color SUB => _dark ? Color.FromArgb(150, 152, 160) : Color.FromArgb(122, 124, 132);
        private Color FIELD => _dark ? Color.FromArgb(32, 32, 36) : Color.FromArgb(245, 245, 247);

        public ProviderSettings Result { get; private set; }

        public ProviderForm(ProviderSettings current, bool dark)
        {
            _dark = dark;
            if (current == null) current = new ProviderSettings();

            Text = "接口设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(520, 392);
            BackColor = BG;
            ForeColor = FG;
            Font = new Font("Microsoft YaHei UI", 9F);

            foreach (var p in Providers.All) _provider.Items.Add(p.Name);
            _provider.DropDownStyle = ComboBoxStyle.DropDownList;
            _provider.Location = new Point(24, 42);
            _provider.Size = new Size(472, 26);
            _provider.BackColor = FIELD;
            _provider.ForeColor = FG;
            _provider.SelectedIndexChanged += (s, e) => Sync();

            AddLabel("接口", 22);
            Controls.Add(_provider);

            AddLabel("接口地址", 86);
            _url.Location = new Point(24, 106);
            _url.Size = new Size(472, 26);
            _url.BackColor = FIELD;
            _url.ForeColor = FG;
            _url.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(_url);

            AddLabel("模型", 152);
            _model.Location = new Point(24, 172);
            _model.Size = new Size(472, 26);
            _model.BackColor = FIELD;
            _model.ForeColor = FG;
            _model.BorderStyle = BorderStyle.FixedSingle;
            Controls.Add(_model);

            AddLabel("API Key", 218);
            _key.Location = new Point(24, 238);
            _key.Size = new Size(472, 26);
            _key.BackColor = FIELD;
            _key.ForeColor = FG;
            _key.BorderStyle = BorderStyle.FixedSingle;
            _key.UseSystemPasswordChar = true;
            Controls.Add(_key);

            _note.Location = new Point(24, 276);
            _note.Size = new Size(472, 58);
            _note.ForeColor = SUB;
            _note.BackColor = BG;
            Controls.Add(_note);

            _ok.Text = "保存";
            _ok.Location = new Point(286, 344);
            _ok.Size = new Size(100, 34);
            _ok.BackColor = Color.FromArgb(32, 96, 220);
            _ok.ForeColor = Color.White;
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.FlatAppearance.BorderSize = 0;
            _ok.Click += (s, e) => SaveAndClose();
            Controls.Add(_ok);

            _cancel.Text = "取消";
            _cancel.Location = new Point(396, 344);
            _cancel.Size = new Size(100, 34);
            _cancel.BackColor = FIELD;
            _cancel.ForeColor = FG;
            _cancel.FlatStyle = FlatStyle.Flat;
            _cancel.FlatAppearance.BorderColor = SUB;
            _cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(_cancel);

            AcceptButton = _ok;
            CancelButton = _cancel;

            // 初始值
            var cur = Providers.Find(current.ProviderId);
            int idx = Providers.All.IndexOf(cur);
            _provider.SelectedIndex = idx < 0 ? 0 : idx;
            _url.Text = (cur.Editable && !string.IsNullOrWhiteSpace(current.BaseUrl)) ? current.BaseUrl : cur.BaseUrl;
            _model.Text = string.IsNullOrEmpty(current.Model) ? cur.DefaultModel : current.Model;
            _key.Text = current.ApiKey ?? "";
            Sync();
        }

        private void AddLabel(string text, int y)
        {
            Controls.Add(new Label
            {
                Text = text,
                Location = new Point(24, y),
                AutoSize = true,
                ForeColor = SUB,
                BackColor = BG,
            });
        }

        private ProviderProfile Current =>
            _provider.SelectedIndex >= 0 ? Providers.All[_provider.SelectedIndex] : Providers.All[0];

        private void Sync()
        {
            var p = Current;
            bool official = p.Kind == ProviderKind.Official;

            _url.ReadOnly = !p.Editable;
            _model.ReadOnly = official;
            _key.ReadOnly = official;
            _key.Enabled = !official;

            if (!p.Editable) _url.Text = p.BaseUrl;
            if (official)
            {
                _model.Text = p.DefaultModel;
                _note.Text = "使用 Nexora 账号登录，按账号额度计费，不需要填写密钥。";
            }
            else if (p.Editable)
            {
                if (string.IsNullOrWhiteSpace(_url.Text) || !_url.Text.StartsWith("http"))
                    _url.Text = p.BaseUrl;
                _note.Text = "自定义接口需兼容 OpenAI 的 /chat/completions 流式格式。\r\n密钥只保存在本机，不会上传到 Nexora。";
            }
            else
            {
                if (string.IsNullOrWhiteSpace(_model.Text)) _model.Text = p.DefaultModel;
                _note.Text = "密钥只保存在本机配置文件，不会上传到 Nexora，也不会写入日志。\r\n" + p.ModelHint;
            }
        }

        private void SaveAndClose()
        {
            var p = Current;
            string key = _key.Text.Trim();
            if (p.Kind != ProviderKind.Official && key.Length == 0)
            {
                MessageBox.Show(this, "填一下这一家的 API Key，或者切回 Nexora 官方。", "接口设置",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Result = new ProviderSettings
            {
                ProviderId = p.Id,
                Model = _model.Text.Trim(),
                ApiKey = p.Kind == ProviderKind.Official ? "" : key,
                BaseUrl = p.Editable ? _url.Text.Trim() : "",
            };
            ProviderStore.Save(Result);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
