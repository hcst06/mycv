using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private readonly ComboBox runEntry = new StudioCombo();
        private readonly RichTextBox runLog = new RichTextBox();
        private readonly TextBox runInput = new TextBox();
        private readonly System.Windows.Forms.Timer outputTimer = new System.Windows.Forms.Timer { Interval = 90 };
        private readonly StringBuilder incoming = new StringBuilder();
        private readonly object outputLock = new object();
        private Button run, stop, terminalToggle, webPage, interpreterButton, sendInput, askOutput, commandPrompt;
        private TableLayoutPanel terminalBody;
        private PythonSession session;
        private EnvironmentPreferences environments = EnvironmentPreferences.Load(Workspace.Local);
        private string sessionInterpreter, confirmedMismatch, localUrl;
        private bool expanded, stopping, closingTerminal, checkingPython;
        private int generation, probeGeneration;
        private const int LogLimit = 100000;

        private Control BuildTerminal()
        {
            var area = Design.Table(1, 2);
            area.BackColor = Design.Line; area.Padding = new Padding(0, 1, 0, 0);
            Design.Col(area, -1); Design.Row(area, 45); Design.Row(area, -1);
            var bar = Design.Table(6, 1);
            bar.BackColor = Design.Paper; bar.Padding = new Padding(9, 0, 9, 0);
            Design.Col(bar, 79); Design.Col(bar, -1); Design.Col(bar, 89); Design.Col(bar, 64); Design.Col(bar, 90); Design.Col(bar, 104); Design.Row(bar, -1);
            terminalToggle = StudioStyle.IconButton("终端", "terminal", false);
            run = StudioStyle.IconButton("运行 F5", "play", true);
            stop = StudioStyle.IconButton("停止", "stop", false);
            webPage = StudioStyle.IconButton("打开网页", "arrow-up-right", false);
            interpreterButton = StudioStyle.IconButton("机房环境", "monitor", false);
            terminalToggle.AccessibleName = "展开或收起运行终端";
            run.AccessibleName = "运行 Python"; stop.AccessibleName = "停止"; webPage.AccessibleName = "打开网页";
            interpreterButton.AccessibleName = "Python 运行环境";
            Button[] buttons = { terminalToggle, run, stop, webPage, interpreterButton };
            foreach (Button b in buttons) { b.Dock = DockStyle.Fill; b.Margin = new Padding(2, 7, 2, 6); }
            runEntry.DropDownStyle = ComboBoxStyle.DropDownList; runEntry.AccessibleName = "运行入口脚本";
            runEntry.BackColor = Color.White; runEntry.ForeColor = Design.Ink;
            runEntry.Anchor = AnchorStyles.Left | AnchorStyles.Right; runEntry.Margin = new Padding(4, 0, 7, 0);
            runEntry.SelectedIndexChanged += delegate { UpdateRunControls(); };
            bar.Controls.Add(terminalToggle, 0, 0); bar.Controls.Add(runEntry, 1, 0); bar.Controls.Add(run, 2, 0);
            bar.Controls.Add(stop, 3, 0); bar.Controls.Add(webPage, 4, 0); bar.Controls.Add(interpreterButton, 5, 0);
            bar.SizeChanged += delegate {
                bool compact = bar.Width < 660, narrow = bar.Width < 440;
                bar.ColumnStyles[0].Width = narrow ? 38 : 79;
                bar.ColumnStyles[2].Width = narrow ? 39 : compact ? 72 : 89;
                bar.ColumnStyles[3].Width = compact ? 35 : 68;
                bar.ColumnStyles[4].Width = compact ? 35 : 91;
                terminalToggle.Text = narrow ? "" : "终端"; run.Text = narrow ? "" : compact ? "运行" : "运行 F5";
                stop.Text = compact ? "" : "停止"; webPage.Text = compact ? "" : "打开网页";
            };
            tips.SetToolTip(terminalToggle, "展开或收起 Python 终端");
            tips.SetToolTip(runEntry, "选择要运行的 Python 入口脚本");
            tips.SetToolTip(run, "运行所选的 Python 入口脚本（F5）"); tips.SetToolTip(stop, "停止当前程序及其子进程（Shift+F5）");
            tips.SetToolTip(webPage, "在默认浏览器打开程序输出的本机网址");
            terminalToggle.Click += delegate { expanded = !expanded; SizeTerminal(); };
            run.Click += delegate { Attempt(RunPython); }; stop.Click += delegate { Attempt(StopPython); };
            webPage.Click += delegate { if (localUrl != null) Attempt(delegate { Process.Start(new ProcessStartInfo(localUrl) { UseShellExecute = true }); }); };
            interpreterButton.Click += delegate { Attempt(ChooseInterpreter); };
            terminalBody = Design.Table(1, 2); terminalBody.BackColor = Color.White;
            terminalBody.Padding = new Padding(12, 7, 10, 7);
            Design.Col(terminalBody, -1); Design.Row(terminalBody, -1); Design.Row(terminalBody, 34);
            runLog.Dock = DockStyle.Fill; runLog.BorderStyle = BorderStyle.None; runLog.ReadOnly = true; runLog.DetectUrls = false;
            runLog.HideSelection = false; runLog.BackColor = Color.White; runLog.ForeColor = Design.Ink;
            runLog.Font = new Font("Consolas", 10); runLog.AccessibleName = "Python 终端输出";
            var inputBar = Design.Table(4, 1); Design.Col(inputBar, -1); Design.Col(inputBar, 97); Design.Col(inputBar, 74); Design.Col(inputBar, 108); Design.Row(inputBar, -1);
            var inputField = StudioStyle.Card(Design.Paper, Design.Line, 7);
            inputField.Dock = DockStyle.Fill; inputField.Margin = new Padding(0, 2, 3, 2);
            inputField.Padding = new Padding(8, 6, 6, 2);
            runInput.Font = new Font("Consolas", 10); runInput.BackColor = Design.Paper; runInput.ForeColor = Design.Ink;
            runInput.Dock = DockStyle.Fill; runInput.AccessibleName = "程序标准输入"; runInput.BorderStyle = BorderStyle.None;
            inputField.Controls.Add(runInput);
            sendInput = StudioStyle.IconButton("发送输入", "send", false);
            askOutput = StudioStyle.IconButton("问 AI", "spark", false);
            commandPrompt = StudioStyle.IconButton("系统命令行", "terminal", false);
            sendInput.AccessibleName = "发送输入"; commandPrompt.AccessibleName = "系统命令行";
            foreach (Button b in new[] { sendInput, askOutput, commandPrompt }) { b.Dock = DockStyle.Fill; b.Margin = new Padding(2); }
            inputBar.SizeChanged += delegate {
                bool narrow = inputBar.Width < 430;
                inputBar.ColumnStyles[1].Width = narrow ? 37 : 97;
                inputBar.ColumnStyles[3].Width = narrow ? 37 : 108;
                sendInput.Text = narrow ? "" : "发送输入"; commandPrompt.Text = narrow ? "" : "系统命令行";
            };
            tips.SetToolTip(commandPrompt, "在项目目录打开 Windows 命令提示符，所选 Python 优先");
            tips.SetToolTip(runInput, "执行到 input() 时，在这里填写内容并按 Enter");
            tips.SetToolTip(askOutput, "把选中的输出或末尾报错放进提问框，确认后再发送");
            runInput.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Attempt(SendInput); }
            };
            sendInput.Click += delegate { Attempt(SendInput); }; askOutput.Click += delegate { AskAboutOutput(); };
            commandPrompt.Click += delegate { Attempt(OpenCommandPrompt); };
            inputBar.Controls.Add(inputField, 0, 0); inputBar.Controls.Add(sendInput, 1, 0); inputBar.Controls.Add(askOutput, 2, 0);
            inputBar.Controls.Add(commandPrompt, 3, 0);
            terminalBody.Controls.Add(new EditorScrollHost(runLog), 0, 0); terminalBody.Controls.Add(inputBar, 0, 1);
            area.Controls.Add(bar, 0, 0); area.Controls.Add(terminalBody, 0, 1);
            outputTimer.Tick += delegate { FlushOutput(); };
            SizeTerminal(); UpdateRunControls();
            return area;
        }

        private void SizeTerminal()
        {
            if (terminalBody == null || work.RowStyles.Count < 2) return;
            terminalBody.Visible = expanded;
            int height = expanded ? Math.Max(153, Math.Min(224, work.ClientSize.Height / 3)) : 46;
            if (work.RowStyles[1].Height != height) work.RowStyles[1].Height = height;
        }
        private static bool IsPython(string file) { return String.Equals(Path.GetExtension(file), ".py", StringComparison.OrdinalIgnoreCase); }
        private void LoadRunEntries(bool reload)
        {
            string current = reload ? runEntry.SelectedItem as string : null;
            if (!reload && session == null)
            {
                expanded = false; SizeTerminal(); runLog.Clear(); runInput.Clear(); localUrl = null;
            }
            runEntry.BeginUpdate(); runEntry.Items.Clear();
            foreach (string f in files) if (IsPython(f)) runEntry.Items.Add(f);
            if (current != null && runEntry.Items.Contains(current)) runEntry.SelectedItem = current;
            else {
                foreach (string f in new[] { "app.py", "run.py", "main.py", "manage.py" })
                    if (runEntry.Items.Contains(f)) { runEntry.SelectedItem = f; break; }
                if (runEntry.SelectedIndex < 0 && runEntry.Items.Count > 0) runEntry.SelectedIndex = 0;
            }
            runEntry.EndUpdate(); UpdateRunControls();
        }
        private void UpdateRunControls()
        {
            if (askOutput == null) return;
            bool active = session != null;
            run.Enabled = !active && !checkingPython && EditingAllowed && runEntry.SelectedIndex >= 0;
            runEntry.Enabled = !active && !checkingPython && runEntry.Items.Count > 0; stop.Enabled = checkingPython || active && !stopping;
            runInput.Enabled = sendInput.Enabled = active && !stopping;
            webPage.Enabled = active && !stopping && localUrl != null; interpreterButton.Enabled = !active && !checkingPython;
            interpreterButton.Text = environments.PlaceName() + "环境";
            tips.SetToolTip(interpreterButton, "当前为" + environments.PlaceName() + "，点此切换场景、检测依赖或指定 Python");
            askOutput.Enabled = CanAsk && running == null && runLog.TextLength > 0;
            commandPrompt.Enabled = !checkingPython && root != null && Directory.Exists(root);
        }
        private void DetectEnvironment(Action<PythonEnvironmentResult> next)
        {
            if (checkingPython) return;
            string directory = root, place = environments.Place, choice = environments.CurrentChoice();
            string entry = runEntry.SelectedItem as string;
            int ticket = ++probeGeneration;
            checkingPython = true; UpdateRunControls(); SetStatus("正在检测" + environments.PlaceName() + "的 Python 和课程依赖…");
            Task.Factory.StartNew(delegate {
                PythonEnvironmentResult result = null; string error = null;
                try { result = PythonEnvironments.Resolve(directory, place, choice, entry); }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate {
                        if (closingTerminal || ticket != probeGeneration) return;
                        checkingPython = false; UpdateRunControls();
                        if (error != null) { runLog.AppendText("环境检测失败：" + error + "\n"); SetStatus(error); return; }
                        Attempt(delegate { next(result); });
                    });
                }
                catch (InvalidOperationException) { }
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }
        private void CancelDetection()
        {
            if (!checkingPython) return;
            ++probeGeneration; checkingPython = false; UpdateRunControls();
        }
        private void OpenCommandPrompt()
        {
            if (root == null) return;
            if (session != null) { LaunchShell(sessionInterpreter); return; }
            DetectEnvironment(delegate(PythonEnvironmentResult result) { LaunchShell(result.CanLaunch ? result.Executable : null); });
        }
        private void LaunchShell(string python)
        {
            var shell = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d") {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = false
            };
            if (File.Exists(python))
            {
                string directory = Path.GetDirectoryName(python);
                shell.EnvironmentVariables["COURSE_PYTHON"] = python;
                shell.EnvironmentVariables["PATH"] = directory + ";" + Path.Combine(directory, "Scripts") + ";" + shell.EnvironmentVariables["PATH"];
            }
            using (Process command = Process.Start(shell)) { }
            SetStatus("已打开项目命令行" + (File.Exists(python) ? "  ·  " + python : ""));
        }
        private void ChooseInterpreter()
        {
            string place, room, dorm;
            if (!EnvironmentDialog.Choose(this, root, environments.Place, environments.Room, environments.Dorm, out place, out room, out dorm, runEntry.SelectedItem as string))
                return;
            var changed = new EnvironmentPreferences { Place = place, Room = room, Dorm = dorm };
            changed.Save(Workspace.Local); environments = changed; confirmedMismatch = null;
            UpdateRunControls(); SetStatus("当前使用" + changed.PlaceName() + "的 Python 设置。");
        }
        private void RunPython()
        {
            if (session != null || checkingPython || !EditingAllowed || runEntry.SelectedItem == null || !ChooseRunVersion()) return;
            string relative = (string)runEntry.SelectedItem;
            ProjectFiles.Read(root, relative);
            expanded = true; SizeTerminal(); localUrl = null; runLog.Clear(); runInput.Clear();
            runLog.AppendText("[" + environments.PlaceName() + "] 检测入口 " + relative + " 的 Python 环境…\n");
            DetectEnvironment(delegate(PythonEnvironmentResult environment) {
                runLog.AppendText(environment.Description + (String.IsNullOrEmpty(environment.Version) ? "" : "  ·  Python " + environment.Version) +
                    "\n" + environment.Dependencies + "\n");
                if (!environment.CanLaunch)
                {
                    SetStatus("没有可启动的 Python。点「" + environments.PlaceName() + "环境」可重新检测或指定解释器。"); return;
                }
                if (!environment.Usable)
                {
                    string why = root + "\n" + environment.Executable + "\n" + environment.Version + "\n" + environment.Dependencies;
                    if (confirmedMismatch != why)
                    {
                        var reply = MessageBox.Show(this,
                            environment.Dependencies + "\n\n所选解释器可以启动，但部分课程依赖不匹配。本次打开项目期间仍使用它吗？选“否”可切换环境。",
                            "确认课程依赖", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                        if (reply == DialogResult.No) { ChooseInterpreter(); return; }
                        if (reply != DialogResult.Yes) { SetStatus("已取消运行"); return; }
                        confirmedMismatch = why;
                    }
                }
                StartScript(environment.Executable, relative);
            });
        }
        private void StartScript(string executable, string relative)
        {
            string script = Path.Combine(root, relative);
            runLog.AppendText("Python  " + executable + "\n脚本    " + relative + "\n\n");
            sessionInterpreter = executable;
            stopping = false; int ticket = ++generation;
            lock (outputLock) incoming.Length = 0;
            session = PythonSession.Start(executable, script, root, delegate(string bytes) {
                lock (outputLock) {
                    if (ticket != generation) return;
                    incoming.Append(bytes);
                    if (incoming.Length > LogLimit) incoming.Remove(0, incoming.Length - LogLimit);
                }
            }, delegate(int code) {
                try { BeginInvoke((MethodInvoker)delegate {
                    if (ticket != generation || closingTerminal) return;
                    FlushOutput(); outputTimer.Stop(); var finished = session; session = null;
                    if (finished != null) finished.Dispose();
                    runLog.AppendText(stopping ? "\n[程序已停止]\n" : "\n[进程结束，退出码 " + code + "]\n");
                    SetStatus(stopping ? "运行已停止" : "Python 已结束  ·  退出码 " + code);
                    stopping = false; UpdateRunControls();
                }); } catch (InvalidOperationException) { }
            });
            outputTimer.Start(); UpdateRunControls(); SetStatus("正在运行 " + relative);
        }
        private static readonly Regex Loopback = new Regex(@"https?://(?:127\.0\.0\.1|localhost|0\.0\.0\.0|\[::1\])(?=[:/\s]|$)(?::[0-9]{1,5})?(?:/[A-Za-z0-9_/%?&=.~#-]*)?", RegexOptions.IgnoreCase);
        private void FlushOutput()
        {
            string chunk;
            lock (outputLock) { if (incoming.Length == 0) return; chunk = incoming.ToString(); incoming.Length = 0; }
            runLog.AppendText(chunk);
            if (runLog.TextLength > LogLimit) { runLog.Select(0, runLog.TextLength - LogLimit); runLog.SelectedText = ""; }
            runLog.Select(runLog.TextLength, 0); runLog.ScrollToCaret();
            if (localUrl == null)
            {
                string transcript = runLog.Text;
                int end = transcript.LastIndexOf('\n');
                if (end < 0) { UpdateRunControls(); return; }
                string complete = transcript.Substring(0, end + 1);
                var match = Loopback.Match(complete, Math.Max(0, end - chunk.Length - 512));
                Uri uri;
                if (match.Success && Uri.TryCreate(match.Value.Replace("://0.0.0.0", "://127.0.0.1"), UriKind.Absolute, out uri))
                    localUrl = uri.AbsoluteUri;
            }
            UpdateRunControls();
        }
        private void SendInput()
        {
            if (session == null || stopping) return;
            string line = runInput.Text; session.SendLine(line);
            runLog.AppendText(line + "\n"); runInput.Clear();
        }
        private void StopPython()
        {
            if (checkingPython) { CancelDetection(); runLog.AppendText("[已取消环境检测]\n"); SetStatus("已取消，未启动脚本"); return; }
            if (session == null || stopping) return;
            stopping = true; UpdateRunControls(); SetStatus("正在停止 Python…"); session.Stop();
        }
        private bool LeaveRunningProject()
        {
            if (session == null) return true;
            if (MessageBox.Show(this, "打开其他模板前，需要停止当前正在运行的 Python 程序。继续吗？",
                "打开项目文件夹", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return false;
            generation++; outputTimer.Stop(); session.Dispose(); session = null; stopping = false; return true;
        }
        private void CloseTerminal()
        {
            closingTerminal = true; ++probeGeneration; generation++; outputTimer.Stop(); outputTimer.Dispose();
            if (session != null) { session.Dispose(); session = null; }
        }
        private void AskAboutOutput()
        {
            if (!CanAsk || running != null || runLog.TextLength == 0) return;
            string excerpt = runLog.SelectedText;
            if (excerpt.Length == 0) { int start = runLog.Text.IndexOf("\n\n", StringComparison.Ordinal); excerpt = runLog.Text.Substring(start < 0 ? 0 : start + 2); }
            if (excerpt.Length > 2200) excerpt = excerpt.Substring(excerpt.Length - 2200);
            FocusQuestion(); question.Text = "请结合这段 Python 运行输出解释发生了什么，以及我该怎样检查。\r\n" + excerpt.Trim();
            question.Select(question.TextLength, 0); SetStatus("已将运行输出放入提问框，可编辑后发送。");
        }
    }
}
