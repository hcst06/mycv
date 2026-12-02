using System;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CoursePilot
{
    internal sealed class EnvironmentDialog : Form
    {
        private sealed class Choice
        {
            public int Mode;
            public string Path, Confirmed;
            public Choice(string token)
            {
                Confirmed = String.IsNullOrWhiteSpace(token) ? "auto" : token;
                Mode = Confirmed == "auto" ? 0 : Confirmed == "bundled" ? 1 : 2;
                Path = Mode == 2 ? Confirmed : "";
            }
            public string Token { get { return Mode == 0 ? "auto" : Mode == 1 ? "bundled" : Path.Trim(); } }
        }

        private readonly string root, entryRelative;
        private readonly Choice room, dorm;
        private readonly ComboBox location = new StudioCombo(), source = new StudioCombo();
        private readonly TextBox custom = new TextBox(), report = new TextBox();
        private readonly Label priority = Design.Label("", 9, Design.Muted, false);
        private readonly Button browse = Design.Button("浏览…", false), probe = Design.Button("检测环境", false), apply = Design.Button("应用", true);
        private readonly TableLayoutPanel layout;
        private bool loading, busy;
        private int revision;
        private Choice Current { get { return location.SelectedIndex == 1 ? dorm : room; } }
        private string Place { get { return location.SelectedIndex == 1 ? "dorm" : "room"; } }

        public static bool Choose(IWin32Window owner, string root, string currentPlace, string roomChoice, string dormChoice,
            out string selectedPlace, out string selectedRoom, out string selectedDorm, string entryRelative = null)
        {
            selectedPlace = currentPlace; selectedRoom = roomChoice; selectedDorm = dormChoice;
            using (var dialog = new EnvironmentDialog(root, currentPlace, roomChoice, dormChoice, entryRelative))
            {
                Rectangle area = Screen.FromHandle(owner == null ? IntPtr.Zero : owner.Handle).WorkingArea;
                dialog.Size = new Size(Math.Min(dialog.Width, area.Width), Math.Min(dialog.Height, area.Height));
                if (dialog.ShowDialog(owner) != DialogResult.OK) return false;
                selectedPlace = dialog.Place; selectedRoom = dialog.room.Confirmed; selectedDorm = dialog.dorm.Confirmed;
                return true;
            }
        }

        private EnvironmentDialog(string root, string place, string roomChoice, string dormChoice, string entryRelative)
        {
            this.root = root; this.entryRelative = entryRelative;
            room = new Choice(roomChoice); dorm = new Choice(dormChoice);
            Text = "Python 运行环境"; Font = Design.Font(9, false); BackColor = Color.White;
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false;
            ClientSize = new Size(592, 438); MinimumSize = new Size(460, 365);
            layout = Design.Table(1, 7); layout.Padding = new Padding(20, 14, 20, 12);
            Design.Col(layout, -1);
            foreach (int size in new[] { 35, 31, 40, 40, 28, -1, 43 }) Design.Row(layout, size);
            Controls.Add(layout);
            layout.Controls.Add(Design.Label("Python 运行环境", 15, Design.Ink, true), 0, 0);

            var selectors = Design.Table(4, 1);
            Design.Col(selectors, 67); Design.Col(selectors, 95); Design.Col(selectors, 78); Design.Col(selectors, -1); Design.Row(selectors, -1);
            selectors.Controls.Add(Design.Label("使用地点", 9, Design.Ink, false), 0, 0);
            location.DropDownStyle = ComboBoxStyle.DropDownList; location.Dock = DockStyle.Fill; location.AccessibleName = "使用地点";
            location.BackColor = Color.White; location.ForeColor = Design.Ink;
            location.Items.AddRange(new[] { "机房", "宿舍" }); selectors.Controls.Add(location, 1, 0);
            var sourceLabel = Design.Label("环境来源", 9, Design.Ink, false); sourceLabel.TextAlign = ContentAlignment.MiddleCenter;
            selectors.Controls.Add(sourceLabel, 2, 0);
            source.DropDownStyle = ComboBoxStyle.DropDownList; source.Dock = DockStyle.Fill; source.AccessibleName = "环境来源";
            source.BackColor = Color.White; source.ForeColor = Design.Ink;
            source.Items.AddRange(new[] { "自动选择", "软件自带 Python", "指定本机解释器" }); selectors.Controls.Add(source, 3, 0);
            layout.Controls.Add(selectors, 0, 1);
            layout.Controls.Add(priority, 0, 2);
            var picker = Design.Table(2, 1);
            Design.Col(picker, -1); Design.Col(picker, 72); Design.Row(picker, -1);
            custom.Anchor = AnchorStyles.Left | AnchorStyles.Right; custom.AccessibleName = "python.exe 路径";
            browse.Anchor = AnchorStyles.Left; browse.Width = 65; browse.Height = 27;
            picker.Controls.Add(custom, 0, 0); picker.Controls.Add(browse, 1, 0); layout.Controls.Add(picker, 0, 3);
            layout.Controls.Add(Design.Label("检测结果", 9, Design.Ink, true), 0, 4);
            report.Multiline = true; report.ReadOnly = true; report.Dock = DockStyle.Fill; report.ScrollBars = ScrollBars.Vertical;
            report.BackColor = Design.Paper; report.ForeColor = Design.Ink; report.BorderStyle = BorderStyle.None; report.AccessibleName = "检测结果";
            var results = StudioStyle.Card(Design.Paper, Design.Line, 9);
            results.Dock = DockStyle.Fill; results.Padding = new Padding(12, 10, 11, 8);
            results.Controls.Add(report); layout.Controls.Add(results, 0, 5);
            var footer = Design.Table(4, 1);
            Design.Col(footer, 102); Design.Col(footer, -1); Design.Col(footer, 80); Design.Col(footer, 80); Design.Row(footer, -1);
            var cancel = Design.Button("取消", false);
            probe.Anchor = AnchorStyles.Left; apply.Anchor = cancel.Anchor = AnchorStyles.Right;
            cancel.Width = apply.Width = 72; cancel.DialogResult = DialogResult.Cancel;
            footer.Controls.Add(probe, 0, 0); footer.Controls.Add(cancel, 2, 0); footer.Controls.Add(apply, 3, 0); layout.Controls.Add(footer, 0, 6);
            CancelButton = cancel; apply.DialogResult = DialogResult.OK;
            location.SelectedIndexChanged += delegate { LoadChoice(); };
            source.SelectedIndexChanged += delegate
            {
                if (loading) return;
                Current.Mode = source.SelectedIndex; LoadChoice();
            };
            custom.TextChanged += delegate
            {
                if (loading) return;
                Current.Path = custom.Text; RequireProbe();
            };
            browse.Click += delegate
            {
                using (var pickerDialog = new OpenFileDialog { Title = "选择 Python 解释器", Filter = "Python 解释器 (python*.exe)|python*.exe|可执行文件 (*.exe)|*.exe" })
                {
                    if (File.Exists(custom.Text)) pickerDialog.FileName = custom.Text;
                    if (pickerDialog.ShowDialog(this) == DialogResult.OK) custom.Text = pickerDialog.FileName;
                }
            };
            probe.Click += delegate { Probe(); };
            location.SelectedIndex = place == "dorm" ? 1 : 0;
            Shown += delegate { Probe(); };
        }

        private void LoadChoice()
        {
            loading = true;
            try
            {
                source.SelectedIndex = Current.Mode;
                custom.Text = Current.Path;
                bool chooseFile = Current.Mode == 2;
                var picker = (Control)custom.Parent;
                picker.Visible = chooseFile;
                layout.RowStyles[3].Height = chooseFile ? 40 : 0;
                priority.Text = Current.Mode == 0 ?
                    (Place == "room" ? "机房优先检测软件自带的 Python。" : "宿舍优先检测项目虚拟环境和本机 Python。") + "自动选择时会核对项目依赖。" :
                    (chooseFile ? "选择该地点使用的 python.exe，可直接粘贴完整路径。" : "从软件目录中的 runtime 加载适用于这台电脑的 Python。");
            }
            finally { loading = false; }
            RequireProbe();
        }

        private void RequireProbe()
        {
            revision++;
            apply.Enabled = false;
            probe.Enabled = !busy && (Current.Mode != 2 || !String.IsNullOrWhiteSpace(Current.Path));
            report.Text = busy ? "上一次检测正在结束，请稍候。" : "点击「检测环境」检查解释器和项目依赖。";
        }

        private void Probe()
        {
            if (busy || !probe.Enabled) return;
            int requested = revision;
            string place = Place, token = Current.Token;
            var choice = Current;
            busy = true; probe.Enabled = apply.Enabled = false;
            report.Text = "正在本机检测 Python 版本和项目依赖…";
            var worker = new BackgroundWorker();
            bool canLaunch = false;
            string details = "";
            worker.DoWork += delegate
            {
                var result = PythonEnvironments.Resolve(root, place, token, entryRelative);
                canLaunch = result.CanLaunch;
                var text = new StringBuilder();
                if (!canLaunch) text.AppendLine("解释器未能启动。可切换来源后重新检测。");
                else if (!result.Usable) text.AppendLine("Python 可以启动，项目依赖存在冲突。此环境可能无法运行当前项目。");
                else if (!result.VerifiedDependencies) text.AppendLine("Python 可以启动，部分依赖需要运行项目时确认。");
                else text.AppendLine("环境检测通过。");
                if (!String.IsNullOrWhiteSpace(result.Description)) text.AppendLine(result.Description);
                if (!String.IsNullOrWhiteSpace(result.Version)) text.AppendLine("Python 版本  " + result.Version);
                if (!String.IsNullOrWhiteSpace(result.Executable)) text.AppendLine("解释器  " + result.Executable);
                if (!String.IsNullOrWhiteSpace(result.Dependencies)) text.AppendLine().AppendLine(result.Dependencies);
                details = text.ToString().TrimEnd();
            };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                try
                {
                    if (Disposing || IsDisposed || !Visible) return;
                    busy = false;
                    if (requested != revision) { RequireProbe(); return; }
                    probe.Enabled = true;
                    if (e.Error != null) { report.Text = "检测失败。" + e.Error.Message; return; }
                    report.Text = details; report.Select(0, 0);
                    if (canLaunch)
                    {
                        choice.Confirmed = token;
                        apply.Enabled = true;
                    }
                }
                finally { worker.Dispose(); }
            };
            worker.RunWorkerAsync();
        }
    }
}
