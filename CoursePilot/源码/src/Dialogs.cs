using System;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace CoursePilot
{
    internal static partial class Dialogs
    {
        private static readonly Color Ink = Design.Ink;
        private static readonly Color Muted = Design.Muted;
        private static readonly Color Teal = Design.Teal;

        public static void Settings(IWin32Window owner)
        {
            Settings(owner, true);
        }

        public static void Settings(IWin32Window owner, bool selectCampus)
        {
            using (Form dialog = NewDialog(owner, "接口设置", new Size(596, 486), false))
            {
                TableLayoutPanel layout = PageLayout();
                layout.Padding = new Padding(16, 12, 16, 10);
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                dialog.Controls.Add(layout);

                TabControl tabs = DialogTabs("接口类型");
                ProfilePage campus = new ProfilePage(true);
                ProfilePage custom = new ProfilePage(false);
                tabs.TabPages.Add(campus);
                tabs.TabPages.Add(custom);
                tabs.SelectedTab = selectCampus ? campus : custom;
                layout.Controls.Add(tabs, 0, 0);

                Button close = Command("关闭", false);
                close.DialogResult = DialogResult.Cancel;
                FlowLayoutPanel footer = Actions();
                footer.Controls.Add(close);
                layout.Controls.Add(footer, 0, 1);
                dialog.CancelButton = close;
                dialog.FormClosing += delegate(object sender, FormClosingEventArgs e)
                {
                    if (!campus.IsDirty && !custom.IsDirty)
                        return;
                    DialogResult answer = MessageBox.Show(dialog, "部分接口设置尚未保存。放弃这些修改并关闭？",
                        "接口设置", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                    e.Cancel = answer != DialogResult.Yes;
                    if (e.Cancel)
                        tabs.SelectedTab = campus.IsDirty ? campus : custom;
                };
                dialog.ShowDialog(owner);
            }
        }

        public static bool Review(IWin32Window owner, string relative, string before, string after, string previewReason = null)
        {
            bool previewOnly = previewReason != null;
            using (Form dialog = NewDialog(owner, previewOnly ? "查看建议差异" : "审阅修改", new Size(884, 600), true))
            {
                TableLayoutPanel layout = PageLayout();
                layout.Padding = new Padding(16, 12, 16, 10);
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                dialog.Controls.Add(layout);

                TextBox path = new TextBox();
                path.Text = relative;
                path.AccessibleName = "目标文件";
                path.ReadOnly = true;
                path.BorderStyle = BorderStyle.None;
                path.BackColor = Color.White;
                path.ForeColor = Ink;
                path.Font = new Font(dialog.Font, FontStyle.Bold);
                path.Dock = DockStyle.Top;
                path.Margin = new Padding(4, 3, 4, 10);
                layout.Controls.Add(path, 0, 0);

                TabControl tabs = DialogTabs("修改预览");
                RichTextBox diff = CodeView("逐行差异");
                diff.Rtf = DiffMarkup(Diff.Preview(before, after));
                tabs.TabPages.Add(CodeTab("差异对比", diff));
                string originalTitle = previewOnly ? "提问时的版本" : "原文件";
                RichTextBox original = CodeView(originalTitle);
                RichTextBox proposed = CodeView("建议版本内容");
                tabs.TabPages.Add(CodeTab(originalTitle, original));
                tabs.TabPages.Add(CodeTab("建议版本", proposed));
                // Populate these on first viewing to avoid formatting three versions up front.
                bool loadedBefore = false;
                bool loadedAfter = false;
                tabs.SelectedIndexChanged += delegate
                {
                    if (tabs.SelectedIndex == 1 && !loadedBefore)
                    {
                        original.Text = before;
                        loadedBefore = true;
                    }
                    if (tabs.SelectedIndex == 2 && !loadedAfter)
                    {
                        proposed.Text = after;
                        loadedAfter = true;
                    }
                };
                layout.Controls.Add(tabs, 0, 1);

                TableLayoutPanel footer = new TableLayoutPanel();
                footer.Dock = DockStyle.Fill;
                footer.AutoSize = true;
                footer.ColumnCount = 2;
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                Label notice = Caption(previewReason ?? "应用后将写入此文件，并保留原文件备份。");
                notice.Anchor = AnchorStyles.Left;
                footer.Controls.Add(notice, 0, 0);
                FlowLayoutPanel buttons = Actions();
                if (!previewOnly)
                {
                    Button apply = Command("应用修改", true);
                    apply.DialogResult = DialogResult.OK;
                    apply.Enabled = !String.Equals(before, after, StringComparison.Ordinal);
                    buttons.Controls.Add(apply);
                }
                Button cancel = Command(previewOnly ? "关闭" : "取消", false);
                cancel.DialogResult = DialogResult.Cancel;
                buttons.Controls.Add(cancel);
                footer.Controls.Add(buttons, 1, 0);
                layout.Controls.Add(footer, 0, 2);
                dialog.CancelButton = cancel;
                dialog.Shown += delegate { diff.Focus(); };
                return dialog.ShowDialog(owner) == DialogResult.OK && !previewOnly;
            }
        }

        private sealed class ProfilePage : TabPage
        {
            private readonly bool isCampus;
            private readonly TextBox url = new TextBox();
            private readonly TextBox model = new TextBox();
            private readonly TextBox key = new TextBox();
            private readonly Label status = Caption("");
            private readonly Button save = Command("保存此接口", true);
            private readonly Button test = Command("测试连接", false);
            private Button import;
            private CancellationTokenSource testing;
            private AiConfig saved;
            private bool loaded;

            public bool IsDirty
            {
                get
                {
                    return loaded && (url.Text != (saved.BaseUrl ?? "") ||
                        model.Text != (saved.Model ?? "") || key.Text != (saved.ApiKey ?? ""));
                }
            }

            public ProfilePage(bool campus)
            {
                isCampus = campus;
                Text = campus ? "校园大模型" : "自定义接口";
                BackColor = Color.White;
                AutoScroll = true;
                TableLayoutPanel form = PageLayout();
                form.Dock = DockStyle.Top;
                form.AutoSize = true;
                form.Padding = new Padding(13, 10, 13, 6);
                Controls.Add(form);

                Label hint = Caption(campus ? "请连接校园网后使用此接口。" : "填写兼容 OpenAI Chat Completions 的接口信息。");
                hint.Margin = new Padding(3, 0, 3, 7);
                AddRow(form, hint);
                AddField(form, "服务地址（Base URL）", url);
                url.ReadOnly = campus;
                AddField(form, "模型名称", model);
                key.UseSystemPasswordChar = true;
                AddField(form, "API 密钥", key);

                FlowLayoutPanel actions = new FlowLayoutPanel();
                actions.Dock = DockStyle.Fill;
                actions.AutoSize = true;
                actions.WrapContents = true;
                actions.Margin = new Padding(0, 8, 0, 0);
                save.Click += delegate { SaveProfile(); };
                actions.Controls.Add(save);
                test.Click += delegate { TestConnection(); };
                actions.Controls.Add(test);
                if (campus)
                {
                    import = Command("导入学校配置…", false);
                    import.Click += delegate { ImportProfile(); };
                    actions.Controls.Add(import);
                }
                AddRow(form, actions);
                status.Margin = new Padding(3, 6, 3, 0);
                AddRow(form, status);
                form.SizeChanged += delegate {
                    status.MaximumSize = new Size(Math.Max(100, form.ClientSize.Width - form.Padding.Horizontal - 6), 0);
                };

                try
                {
                    saved = Providers.Load(campus);
                    SetValues(saved);
                }
                catch (Exception)
                {
                    saved = campus ? Providers.CampusDefaults() : new AiConfig();
                    SetValues(saved);
                    status.ForeColor = Color.Firebrick;
                    status.Text = "原设置无法读取。可重新填写或导入后保存。";
                }
                loaded = true;
                EventHandler changed = delegate
                {
                    if (loaded)
                    {
                        status.ForeColor = Muted;
                        status.Text = IsDirty ? "修改尚未保存。" : "";
                    }
                };
                url.TextChanged += changed;
                model.TextChanged += changed;
                key.TextChanged += changed;
            }

            private void SetValues(AiConfig config)
            {
                url.Text = config.BaseUrl ?? "";
                model.Text = config.Model ?? "";
                key.Text = config.ApiKey ?? "";
            }

            private void TestConnection()
            {
                if (testing != null)
                {
                    test.Enabled = false;
                    status.Text = "正在取消测试…";
                    testing.Cancel();
                    return;
                }
                if (IsDirty)
                {
                    status.ForeColor = Muted;
                    status.Text = "请先点击“保存此接口”，再测试当前设置。";
                    return;
                }
                var config = saved;
                var cancel = new CancellationTokenSource();
                testing = cancel;
                SetTesting(true);
                status.ForeColor = Muted;
                status.Text = "正在向模型发送测试消息…";
                var worker = new BackgroundWorker();
                worker.DoWork += delegate {
                    Providers.Chat(config, "你正在进行接口连通性测试。", "只回复 OK。", cancel.Token);
                };
                worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e) {
                    try
                    {
                        if (IsDisposed || Disposing) return;
                        SetTesting(false);
                        if (cancel.IsCancellationRequested)
                        {
                            status.ForeColor = Muted;
                            status.Text = "已取消连接测试。";
                        }
                        else if (e.Error != null)
                        {
                            status.ForeColor = Color.Firebrick;
                            string message = e.Error is System.IO.IOException || e.Error is ArgumentException ||
                                e.Error is System.IO.InvalidDataException ? e.Error.Message : "请检查服务地址、模型名称和网络连接。";
                            status.Text = "连接失败。" + HideKey(message);
                        }
                        else
                        {
                            status.ForeColor = Teal;
                            status.Text = "连接成功，模型 " + HideKey(config.Model) + " 已回复。";
                        }
                    }
                    finally { testing = null; cancel.Dispose(); worker.Dispose(); }
                };
                worker.RunWorkerAsync();
            }

            private void SetTesting(bool value)
            {
                save.Enabled = url.Enabled = model.Enabled = key.Enabled = !value;
                if (import != null) import.Enabled = !value;
                test.Text = value ? "取消测试" : "测试连接";
                test.Enabled = true;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && testing != null) testing.Cancel();
                base.Dispose(disposing);
            }

            private void SaveProfile()
            {
                try
                {
                    AiConfig input = new AiConfig();
                    input.Name = isCampus ? "campus" : "custom";
                    input.BaseUrl = url.Text.Trim();
                    input.Model = model.Text.Trim();
                    input.ApiKey = key.Text.Trim();
                    Uri oldUrl, newUrl;
                    if (!isCampus && input.ApiKey.Length > 0 && input.ApiKey == saved.ApiKey &&
                        Uri.TryCreate(saved.BaseUrl, UriKind.Absolute, out oldUrl) &&
                        Uri.TryCreate(input.BaseUrl, UriKind.Absolute, out newUrl) &&
                        Uri.Compare(oldUrl, newUrl, UriComponents.SchemeAndServer, UriFormat.UriEscaped,
                            StringComparison.OrdinalIgnoreCase) != 0)
                    {
                        string server = newUrl.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
                        if (MessageBox.Show(FindForm(), "继续在新服务器 " + server + " 上使用原密钥？",
                            "确认接口密钥", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                            MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                    }
                    Providers.Save(isCampus, input);
                    saved = input;
                    SetValues(saved);
                    status.ForeColor = Teal;
                    status.Text = "已保存" + Text + "设置。";
                }
                catch (Exception ex)
                {
                    ShowError("保存失败", ex);
                }
            }

            private void ImportProfile()
            {
                using (OpenFileDialog picker = new OpenFileDialog())
                {
                    picker.Title = "选择学校提供的接口配置说明";
                    picker.Filter = "配置说明 (*.txt)|*.txt|所有文件 (*.*)|*.*";
                    picker.RestoreDirectory = true;
                    if (picker.ShowDialog(FindForm()) != DialogResult.OK) return;
                    try
                    {
                        SetValues(Providers.ImportCampus(picker.FileName));
                        status.ForeColor = Muted;
                        status.Text = IsDirty ? "已读入学校配置。点击“保存此接口”后生效。" : "学校配置与已保存的设置一致。";
                    }
                    catch (Exception ex)
                    {
                        ShowError("导入失败", ex);
                    }
                }
            }

            private void ShowError(string title, Exception ex)
            {
                // File and cryptography errors can contain local paths. Only input errors are user-facing.
                string message = ex is ArgumentException || ex is FormatException || ex is System.IO.InvalidDataException
                    ? ex.Message : "请检查配置文件、服务地址、模型名称和当前帐户的文件权限。";
                MessageBox.Show(FindForm(), HideKey(message), title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            private string HideKey(string value)
            {
                return String.IsNullOrEmpty(key.Text) ? value : value.Replace(key.Text, "••••");
            }
        }

        private static Form NewDialog(IWin32Window owner, string title, Size size, bool zoom)
        {
            Form form = new Form();
            form.Text = title;
            form.Font = Design.Font(9, false);
            form.ForeColor = Ink;
            form.BackColor = Color.White;
            form.StartPosition = FormStartPosition.CenterParent;
            form.MinimizeBox = false;
            form.MaximizeBox = zoom;
            form.ShowInTaskbar = false;
            form.AutoScaleMode = AutoScaleMode.Font;
            Form parent = owner as Form;
            if (parent != null) form.Icon = parent.Icon;
            Rectangle area = owner == null ? Screen.PrimaryScreen.WorkingArea : Screen.FromHandle(owner.Handle).WorkingArea;
            form.ClientSize = size;
            form.MinimumSize = new Size(Math.Min(500, area.Width), Math.Min(340, area.Height));
            form.Size = new Size(Math.Min(form.Width, area.Width), Math.Min(form.Height, area.Height));
            return form;
        }

        private static TableLayoutPanel PageLayout()
        {
            TableLayoutPanel table = new TableLayoutPanel();
            table.Dock = DockStyle.Fill;
            table.ColumnCount = 1;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return table;
        }

        private static TabControl DialogTabs(string name)
        {
            var tabs = new TabControl { Dock = DockStyle.Fill, AccessibleName = name,
                DrawMode = TabDrawMode.OwnerDrawFixed, SizeMode = TabSizeMode.Fixed, ItemSize = new Size(103, 31) };
            tabs.DrawItem += delegate(object sender, DrawItemEventArgs e) {
                bool current = e.Index == tabs.SelectedIndex;
                Rectangle bounds = e.Bounds;
                using (var background = new SolidBrush(current ? Color.White : Design.Paper)) e.Graphics.FillRectangle(background, bounds);
                TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, tabs.Font, bounds, current ? Ink : Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                if (current)
                {
                    using (var line = new SolidBrush(Design.Teal))
                        e.Graphics.FillRectangle(line, bounds.Left + 12, bounds.Bottom - 2, bounds.Width - 24, 2);
                }
                if (tabs.Focused && current) { bounds.Inflate(-4, -4); ControlPaint.DrawFocusRectangle(e.Graphics, bounds); }
            };
            return tabs;
        }

        private static void AddRow(TableLayoutPanel table, Control control)
        {
            int index = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(control, 0, index);
        }

        private static void AddField(TableLayoutPanel table, string title, TextBox editor)
        {
            Label label = Caption(title);
            label.ForeColor = Ink;
            label.Margin = new Padding(3, 6, 3, 2);
            AddRow(table, label);
            editor.AccessibleName = title;
            var field = StudioStyle.Card(Color.White, Design.Line, 7);
            field.Dock = DockStyle.Top; field.Height = 32; field.Padding = new Padding(9, 6, 9, 5);
            field.Margin = new Padding(3, 0, 3, 2);
            editor.BackColor = Color.White; editor.ForeColor = Ink;
            editor.BorderStyle = BorderStyle.None; editor.Dock = DockStyle.Fill;
            field.Controls.Add(editor); AddRow(table, field);
        }

        private static Label Caption(string value)
        {
            Label label = new Label();
            label.AutoSize = true;
            label.ForeColor = Muted;
            label.Text = value;
            return label;
        }

        private static FlowLayoutPanel Actions()
        {
            FlowLayoutPanel panel = new FlowLayoutPanel();
            panel.Dock = DockStyle.Fill;
            panel.FlowDirection = FlowDirection.RightToLeft;
            panel.AutoSize = true;
            panel.WrapContents = false;
            panel.Margin = new Padding(0, 5, 0, 0);
            return panel;
        }

        private static Button Command(string caption, bool primary)
        {
            Button button = Design.Button(caption, primary);
            button.AutoSize = true;
            button.MinimumSize = new Size(81, 31);
            button.Padding = new Padding(9, 2, 9, 2);
            return button;
        }

        private static TabPage CodeTab(string title, RichTextBox editor)
        {
            TabPage page = new TabPage(title);
            page.BackColor = Color.White;
            page.Padding = new Padding(5);
            page.Controls.Add(new EditorScrollHost(editor));
            return page;
        }

        private static RichTextBox CodeView(string label)
        {
            RichTextBox editor = new RichTextBox();
            editor.AccessibleName = label;
            editor.Dock = DockStyle.Fill;
            editor.Font = new Font("Consolas", 10F);
            editor.BackColor = Color.White;
            editor.ForeColor = Ink;
            editor.BorderStyle = BorderStyle.None;
            editor.ReadOnly = true;
            editor.WordWrap = false;
            editor.DetectUrls = false;
            editor.ScrollBars = RichTextBoxScrollBars.Both;
            return editor;
        }

        private static string DiffMarkup(string diff)
        {
            StringBuilder rtf = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0\fmodern Consolas;}}");
            rtf.Append(@"{\colortbl;\red32\green48\blue52;\red0\green105\blue76;\red160\green42\blue53;\red57\green92\blue138;}\f0\fs20\uc1 ");
            bool lineStart = true;
            for (int i = 0; i < diff.Length; i++)
            {
                char ch = diff[i];
                if (lineStart)
                {
                    rtf.Append(ch == '+' ? @"\cf2 " : ch == '-' ? @"\cf3 " : ch == '@' ? @"\cf4 " : @"\cf1 ");
                    lineStart = false;
                }
                if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < diff.Length && diff[i + 1] == '\n') i++;
                    rtf.Append(@"\par ");
                    lineStart = true;
                }
                else if (ch == '\t') rtf.Append(@"\tab ");
                else if (ch == '\\' || ch == '{' || ch == '}') rtf.Append('\\').Append(ch);
                else if (ch < 32 || ch > 126)
                    rtf.Append(@"\u").Append(unchecked((short)ch).ToString(CultureInfo.InvariantCulture)).Append('?');
                else rtf.Append(ch);
            }
            return rtf.Append('}').ToString();
        }
    }
}
