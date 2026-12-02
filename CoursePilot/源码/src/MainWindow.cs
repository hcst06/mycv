using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private string root;
        private List<string> files = new List<string>();
        private readonly List<string> related = new List<string>();
        private readonly Dictionary<string, string> backups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private SourceFile source;
        private HtmlNote note;
        private bool ReadingNote { get { return studyTabs.SelectedIndex == 1; } }
        private bool CanAsk { get { return ProjectMode ? root != null : ReadingNote ? note != null : source != null; } }
        private ProjectChange proposal;
        private AiRequestGrant proposalGrant;
        private readonly Dictionary<string, string> aiUndoBackups = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private string discussion = "";
        private bool changingTree, filling, dirty;
        private CancellationTokenSource running;
        private bool allowEditingDuringRequest;
        private int discussionVersion;
        private bool EditingAllowed { get { return running == null || allowEditingDuringRequest; } }

        internal MainWindow(string initial)
        {
            LayoutWindow();
            InitializeCompletion();
            InitializeDrafts();
            GoHome();
            if (initial != null) Shown += delegate { Attempt(delegate { OpenItem(initial); }); };
            AllowDrop = true;
            DragEnter += delegate(object sender, DragEventArgs e) {
                if (running == null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object sender, DragEventArgs e) {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length == 1 && running == null) Attempt(delegate { OpenItem(paths[0]); });
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (dirty)
                {
                    bool proceed = false;
                    Attempt(delegate { proceed = ResolveDraft(); });
                    if (!proceed) { e.Cancel = true; return; }
                }
                if (running != null) { running.Cancel(); running = null; }
                StopCompletion();
                CloseTerminal();
            };
            FormClosed += delegate { tips.Dispose(); if (!work.IsDisposed && work.Parent == null) work.Dispose(); };
        }

        private void Attempt(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "研码课程助手", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        private void SetStatus(string text)
        {
            if (status != null) { status.Text = text; tips.SetToolTip(status, text); }
        }
        private void Browse()
        {
            using (var dlg = new FolderBrowserDialog { Description = "选择空文件夹或已有课程项目", ShowNewFolderButton = true })
            {
                string last = root ?? Workspace.Last();
                if (!String.IsNullOrEmpty(last) && Directory.Exists(last)) dlg.SelectedPath = last;
                if (dlg.ShowDialog(this) == DialogResult.OK) Attempt(delegate { OpenProject(dlg.SelectedPath, false); });
            }
        }
        private void OpenExample()
        {
            Attempt(delegate {
                string example = Workspace.Example();
                OpenProject(example, false);
                string guide = Path.Combine(example, "课堂笔记.html");
                if (root == example && File.Exists(guide)) LoadNote(guide, false);
            });
        }
        private void BrowseScript()
        {
            if (running != null) return;
            using (var picker = new OpenFileDialog { Title = "打开 Python 程序", Filter = "Python 程序 (*.py)|*.py" })
            {
                if (root != null) picker.InitialDirectory = root;
                if (picker.ShowDialog(this) == DialogResult.OK) Attempt(delegate { OpenItem(picker.FileName); });
            }
        }
        private void OpenItem(string path)
        {
            if (Directory.Exists(path)) { OpenProject(path, false); return; }
            string full = Path.GetFullPath(path);
            if (!File.Exists(full)) throw new FileNotFoundException("找不到所选文件。", full);
            if (IsPython(full))
            {
                string folder = Path.GetDirectoryName(full), relative = Path.GetFileName(full);
                ProjectFiles.Read(folder, relative);
                OpenProject(folder, false, relative); return;
            }
            string ext = Path.GetExtension(full);
            if (String.Equals(ext, ".html", StringComparison.OrdinalIgnoreCase) || String.Equals(ext, ".htm", StringComparison.OrdinalIgnoreCase))
                LoadNote(full, true);
            else SetStatus("可打开模板文件夹、.py 程序或 HTML 笔记。");
        }
        private void ShowWorkbench()
        {
            if (work.Parent == stage) return;
            if (stage.Controls.Count > 0) { var home = stage.Controls[0]; stage.Controls.Remove(home); home.Dispose(); }
            stage.Controls.Add(work);
            SizeWorkspace(); PaintNavigation();
        }
        private void BrowseNote()
        {
            if (running != null) return;
            using (var picker = new OpenFileDialog { Title = "打开老师的 HTML 课堂笔记", Filter = "HTML 课堂笔记 (*.html;*.htm)|*.html;*.htm" })
            {
                if (note != null) picker.InitialDirectory = Path.GetDirectoryName(note.FullPath);
                else if (root != null) picker.InitialDirectory = root;
                if (picker.ShowDialog(this) == DialogResult.OK) Attempt(delegate { LoadNote(picker.FileName, true); });
            }
        }
        private void LoadNote(string path, bool activate)
        {
            if (running != null) return;
            HtmlNote next = HtmlNote.Load(path);
            ShowWorkbench(); next.Display(noteView); note = next;
            noteTitle.Text = note.Name; tips.SetToolTip(noteTitle, note.FullPath);
            if (root == null) { projectTitle.Text = "尚未打开模板"; Workspace.Remember(note.FullPath); }
            if (activate) studyTabs.SelectedIndex = 1;
            ResetDiscussion(); UpdateControls(); UpdatePosition();
            SetStatus("已打开课堂笔记  ·  " + next.Name);
        }

        private bool ResolveDraft()
        {
            if (!dirty) return true;
            var result = MessageBox.Show(this, "“" + source.Relative + "”有未保存的编辑。要先保存吗？", "保存当前文件",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (result == DialogResult.Yes) return SaveManual();
            if (result == DialogResult.No) { ClearLocalDraft(); ShowSource(source); return true; }
            return false;
        }

        private void OpenProject(string path, bool reload, string preferred = null)
        {
            if (running != null || !ResolveDraft()) return;
            string normalized = new DirectoryInfo(path).FullName;
            var folderPaths = new List<string>();
            var assetPaths = new List<string>();
            var next = ProjectFiles.List(normalized, folderPaths, assetPaths);
            bool switching = root != null && !String.Equals(root, normalized, StringComparison.OrdinalIgnoreCase);
            if (switching && !LeaveRunningProject()) return;
            CancelDetection();
            if (!reload) confirmedMismatch = null;
            string activePath = preferred ?? (reload && source != null ? source.Relative : null);
            changingTree = true; tree.BeginUpdate();
            try
            {
                if (!reload) { related.Clear(); backups.Clear(); aiUndoBackups.Clear(); }
                else related.RemoveAll(delegate(string f) { return !next.Contains(f); });
                files = next; root = normalized; dirty = false;
                BindProjectState(normalized);
                if (switching)
                {
                    note = null; noteTitle.Text = "课堂笔记"; tips.SetToolTip(noteTitle, "");
                    noteView.Text = "点击「打开笔记」，选择老师发的 HTML 文件。";
                }
                LoadRunEntries(reload);
                projectTitle.Text = new DirectoryInfo(root).Name; tips.SetToolTip(projectTitle, root);
                Text = projectTitle.Text + "  ·  研码课程助手";
                TreeNode chosen = PopulateProjectTree(files, folderPaths, assetPaths, activePath);
                if (chosen != null) { tree.SelectedNode = chosen; chosen.EnsureVisible(); }
                ShowWorkbench();
                studyTabs.SelectedIndex = 0;
                ResetDiscussion(); ShowSource(null);
                if (chosen != null && chosen.Tag is string) SelectFile((string)chosen.Tag);
            }
            finally { tree.EndUpdate(); changingTree = false; UpdateControls(); }
            Workspace.Remember(preferred == null ? root : Path.Combine(root, preferred));
            SetStatus("已打开 " + projectTitle.Text + "  ·  " + files.Count + " 个源码或文本文件，" + assetPaths.Count + " 个资源文件");
        }

        private static bool IsSource(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".c": case ".cs": case ".cpp": case ".py": case ".java": case ".vb": case ".js": case ".ts":
                case ".php": case ".html": case ".sql": return true;
                default: return false;
            }
        }

        private void SelectNode(object sender, TreeViewCancelEventArgs e)
        {
            if (changingTree) return;
            if (!(e.Node.Tag is string)) return;
            if (source != null && String.Equals(source.Relative, (string)e.Node.Tag, StringComparison.OrdinalIgnoreCase)) return;
            bool ok = false;
            if (running == null) Attempt(delegate {
                if (!ResolveDraft()) return;
                ProjectFiles.Read(root, (string)e.Node.Tag);
                ok = true;
            });
            e.Cancel = !ok;
        }
        private void SelectFile(string relative)
        {
            if (source != null && String.Equals(source.Relative, relative, StringComparison.OrdinalIgnoreCase))
            {
                // Selecting a folder leaves the current editor open. Returning to its node must keep the buffer.
                studyTabs.SelectedIndex = 0;
                return;
            }
            var next = ProjectFiles.Read(root, relative);
            related.RemoveAll(delegate(string f) { return String.Equals(f, relative, StringComparison.OrdinalIgnoreCase); });
            studyTabs.SelectedIndex = 0;
            ResetDiscussion(); ShowSource(next, true);
            if (IsPython(relative) && session == null && !checkingPython) runEntry.SelectedItem = relative;
            SetStatus("已打开 " + relative);
        }
        private void ShowSource(SourceFile next, bool recoverDraft = false)
        {
            InvalidateCompletion();
            string recovered = source == next ? null : OpenLocalDraft(next, recoverDraft);
            filling = true; source = next;
            try
            {
                editor.LoadText(next == null ? "" : next.Relative, recovered ?? (next == null ? "" : next.Text));
                dirty = recovered != null;
                if (proposal != null && (next == null ||
                    !String.Equals(next.Root, proposal.Original.Root, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(next.Relative, proposal.Relative, StringComparison.OrdinalIgnoreCase))) proposal = null;
                if (next == null) fileInfo.Text = "打开课程源文件后即可编辑";
                else
                {
                    string directory = Path.GetDirectoryName(next.Relative);
                    string location = String.IsNullOrEmpty(directory) ? projectTitle.Text : projectTitle.Text + " / " + directory.Replace('\\', '/');
                    fileInfo.Text = location + "   ·   " + next.Encoding.WebName.ToUpperInvariant();
                }
                tips.SetToolTip(fileInfo, next == null ? "" : Path.Combine(root, next.Relative));
            }
            finally { filling = false; UpdateControls(); UpdatePosition(); }
        }
        private static string EditorText(string text) { return text.Replace("\r\n", "\n").Replace('\r', '\n'); }
        private void EditorChanged(object sender, EventArgs e)
        {
            if (filling || source == null) return;
            dirty = EditorText(editor.Box.Text) != EditorText(source.Text);
            if (dirty) ScheduleLocalDraft();
            else ClearLocalDraft();
            UpdateControls();
        }
        private void UpdateControls()
        {
            bool active = source != null, idle = running == null;
            fileTitle.Text = active ? Path.GetFileName(source.Relative) + (dirty ? "  *" : "") : "代码编辑器";
            save.Enabled = EditingAllowed && dirty; undo.Enabled = idle && active && !dirty && backups.ContainsKey(source.Relative);
            editor.Box.ReadOnly = !EditingAllowed || !active;
            open.Enabled = openScript.Enabled = openNote.Enabled = switchNote.Enabled = profile.Enabled = settings.Enabled = tree.Enabled = idle;
            refresh.Enabled = idle && root != null;
            figures.Text = note == null ? "配图" : "配图 " + note.ImageCount;
            figures.Enabled = note != null && note.ImageCount > 0;
            references.Enabled = idle && CanAsk && files.Count > (active ? 1 : 0); references.Text = "参考文件 (" + related.Count + ")";
            tips.SetToolTip(references, related.Count == 0 ? "选择随目标源码一起发送的项目文件" : String.Join("\n", related.ToArray()));
            mode.Enabled = idle && !ReadingNote && (active || root != null); question.Enabled = idle && CanAsk; submit.Enabled = CanAsk;
            submit.Text = idle ? "发送" : "取消";
            review.Enabled = idle && active && !ReadingNote && proposal != null;
            UpdateScope(); UpdateRunControls(); PaintNavigation(); UpdateProjectControls();
        }
        private void UpdatePosition()
        {
            if (position == null) return;
            if (ReadingNote) { position.Text = note == null ? "" : "课堂笔记  ·  只读"; return; }
            if (source == null) { position.Text = ""; return; }
            int at = editor.Box.SelectionStart, ln = editor.Box.GetLineFromCharIndex(at);
            int start = editor.Box.GetFirstCharIndexFromLine(ln);
            position.Text = "行 " + (ln + 1) + "     列 " + (at - Math.Max(start, 0) + 1);
        }

        private bool SaveManual()
        {
            if (!dirty || source == null) return true;
            string ready = ProjectFiles.PrepareManual(source, editor.Box.Text);
            if (ready == source.Text) { ClearLocalDraft(); ShowSource(source); return true; }
            if (!Dialogs.Review(this, source.Relative, source.Text, ready)) return false;
            WriteFile(ready); return true;
        }
        private void WriteFile(string ready, SourceFile aiTarget = null)
        {
            var target = aiTarget ?? source;
            string backup = ProjectFiles.ApplyPrepared(target, ready);
            backups[target.Relative] = backup;
            if (aiTarget == null) aiUndoBackups.Remove(target.Relative);
            else { aiUndoBackups[target.Relative] = backup; proposal = null; }
            ClearLocalDraft();
            ShowSource(ProjectFiles.Read(target.Root, target.Relative));
            SetStatus("已保存 " + target.Relative + "  ·  备份位于项目的 .coursepilot-backups 文件夹");
        }

        private string SingleFileWriteBlock(ProjectChange change)
        {
            var original = change.Original;
            if (source == null || !String.Equals(original.Root, source.Root, StringComparison.OrdinalIgnoreCase) ||
                !String.Equals(original.Relative, source.Relative, StringComparison.OrdinalIgnoreCase))
                return "当前文件已切换，请在目标文件中重新提问。";
            if (dirty) return "编辑器有未保存的内容。先处理草稿，再核对这份建议。";
            if (!ProjectFiles.Same(source.Bytes, original.Bytes))
                return "文件已偏离提问时的版本，请基于当前内容重新生成建议。";
            try
            {
                var disk = ProjectFiles.Read(original.Root, original.Relative);
                if (!ProjectFiles.Same(disk.Bytes, original.Bytes)) return "磁盘文件已变化，请刷新后重新生成建议。";
            }
            catch (IOException ex) { return "暂时无法核对磁盘版本：" + ex.Message; }
            catch (InvalidDataException ex) { return "磁盘文件已无法作为源码读取：" + ex.Message; }
            catch (UnauthorizedAccessException ex) { return "暂时无法核对磁盘版本：" + ex.Message; }
            return null;
        }

        private void HandleSingleFileSuggestion(SourceFile original, string recommended, AiRequestGrant grant)
        {
            if (recommended == null) { SetStatus("回答已完成"); return; }
            var change = new ProjectChange(original.Relative, original, recommended);
            if (ProjectFiles.Same(change.Written.Bytes, original.Bytes)) { SetStatus("文件无需修改"); return; }
            proposal = change; proposalGrant = grant;
            var decision = DecideAiWrite(grant, new[] { change });
            if (decision == AiWriteDecision.Apply) { ApplySingleFileProposal(change, false); return; }
            string block = SingleFileWriteBlock(change);
            if (block != null) { AddMessage("工作台", block + " 可点击「审阅 AI 修改」查看差异。"); SetStatus(block); return; }
            SetStatus(decision == AiWriteDecision.ApproveOnce ? "建议已生成，可先审阅，再决定是否授权本次写入。" :
                "修改建议已生成，点击「审阅 AI 修改」查看差异。");
        }

        private void ReviewProposal()
        {
            var change = proposal;
            if (change == null || source == null || running != null) return;
            string block = SingleFileWriteBlock(change);
            if (!Dialogs.Review(this, change.Relative, change.Original.Text, change.Text, block)) return;
            ApplySingleFileProposal(change, true);
        }

        private void ApplySingleFileProposal(ProjectChange change, bool reviewed)
        {
            if (change != proposal) return;
            string block = SingleFileWriteBlock(change);
            if (block != null)
            {
                AddMessage("工作台", block + " 建议保留在「审阅 AI 修改」。");
                SetStatus(block); return;
            }
            var changes = new[] { change };
            var decision = DecideAiWrite(proposalGrant, changes);
            if (!reviewed && decision != AiWriteDecision.Apply)
            { SetStatus("写入权限已变化，请先审阅建议。"); return; }
            if (decision == AiWriteDecision.ApproveOnce)
            {
                if (!ConfirmAiWriteOnce(changes)) { SetStatus("本次未授权写入，建议已保留。"); return; }
                if (change != proposal) return;
                block = SingleFileWriteBlock(change);
                if (block != null) { SetStatus(block); return; }
            }
            WriteFile(change.Text, change.Original);
            string message = (reviewed ? "已应用修改：" : "已按当前权限自动应用修改：") + change.Relative + "。可在编辑器上方撤销本次写入。";
            AddMessage("工作台", message); SetStatus(message);
        }
        private void RestoreFile()
        {
            string backup;
            if (source == null || dirty || !backups.TryGetValue(source.Relative, out backup)) return;
            string aiBackup;
            bool aiWrite = aiUndoBackups.TryGetValue(source.Relative, out aiBackup) &&
                String.Equals(backup, aiBackup, StringComparison.OrdinalIgnoreCase);
            if (!aiWrite || ActivePermission != AiPermissionMode.ReadOnly)
            {
                if (MessageBox.Show(this, "将“" + source.Relative + "”恢复到最近一次写入前的版本？",
                    "撤销写入", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            }
            if (aiWrite && ActivePermission == AiPermissionMode.ReadOnly && !ConfirmAiUndoOnce(new[] { source.Relative }))
            { SetStatus("本次未授权撤销写入。"); return; }
            ProjectFiles.Restore(source, backup);
            aiUndoBackups.Remove(source.Relative);
            backups.Remove(source.Relative); ShowSource(ProjectFiles.Read(root, source.Relative));
            AddMessage("工作台", "已从备份恢复文件。"); SetStatus("已撤销对 " + source.Relative + " 的最近一次写入");
        }

        private void ChooseReferences()
        {
            using (var dlg = new Form { Text = "选择参考文件", Font = Font, StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Size = new Size(440, 420), MinimumSize = new Size(350, 280) })
            {
                var layout = Design.Table(1, 3); layout.Padding = new Padding(13); Design.Col(layout, -1);
                Design.Row(layout, 37); Design.Row(layout, -1); Design.Row(layout, 40);
                layout.Controls.Add(Design.Label("最多选择 3 个文件，随当前源码一同发送给 AI。", 9, Design.Muted, false), 0, 0);
                var list = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true };
                foreach (string f in files) if (source == null || f != source.Relative) list.Items.Add(f, related.Contains(f));
                list.ItemCheck += delegate(object s, ItemCheckEventArgs e) {
                    if (e.NewValue == CheckState.Checked && list.CheckedItems.Count >= 3)
                    { e.NewValue = CheckState.Unchecked; System.Media.SystemSounds.Beep.Play(); }
                };
                layout.Controls.Add(list, 0, 1);
                var ok = Design.Button("确定", true); ok.Anchor = AnchorStyles.Right; ok.DialogResult = DialogResult.OK;
                layout.Controls.Add(ok, 0, 2); dlg.Controls.Add(layout); dlg.AcceptButton = ok;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    related.Clear(); foreach (object f in list.CheckedItems) related.Add((string)f); UpdateControls();
                }
            }
        }
        private void ResetDiscussion()
        {
            ++discussionVersion;
            proposal = null; discussion = ""; question.Clear(); conversation.Reset();
            if (ProjectMode && root != null)
            {
                RenderProjectDiscussion();
                if (review != null) review.Enabled = false;
                return;
            }
            AddMessage("课程助教", "选中一段模板代码或课堂笔记，告诉我你卡在哪里。也可以直接问当前文件。");
            if (review != null) review.Enabled = false;
        }
        private void FocusQuestion()
        {
            if (!CanAsk || running != null) return;
            ShowWorkbench(); chatOpen = true; SizeWorkspace(); mode.SelectedIndex = 2; question.Focus(); UpdateScope();
        }
        private void UpdateScope()
        {
            if (scope == null || ShowProjectScope()) return;
            bool study = mode.SelectedIndex == 2;
            string pairedName = ReadingNote ? (source == null ? "" : source.Relative) : (note == null ? "" : note.Name);
            pairMaterial.Enabled = study && CanAsk && pairedName.Length > 0 && running == null;
            pairMaterial.Text = "结合" + (ReadingNote ? "模板" : "笔记") + (pairedName.Length == 0 ? "" : " · " + pairedName);
            tips.SetToolTip(pairMaterial, pairMaterial.Text);
            int length = ReadingNote ? noteView.SelectionLength : editor.Box.SelectionLength;
            scope.Text = !CanAsk ? "先打开模板文件或课堂笔记" : !study ? "将发送整个目标文件以生成修改建议" :
                length > 0 ? "提问范围：所选" + (ReadingNote ? "笔记" : "代码") + "（" + length + " 字符）" :
                "提问范围：" + (ReadingNote ? note.Name : source.Relative);
            tips.SetToolTip(scope, scope.Text);
        }
        private void AddMessage(string who, string body)
        {
            bool student = who.StartsWith("你  /  ", StringComparison.Ordinal);
            RichTextBox message = conversation.Append(who, body, student);
            if (!student)
            {
                answer = message;
                copyLatest.Enabled = who != "课程助教";
            }
        }
        private void StartOrCancel()
        {
            InvalidateCompletion();
            if (running != null) { running.Cancel(); SetStatus("正在取消请求…"); return; }
            if (ProjectMode) { StartProjectRequest(); return; }
            int operation = ReadingNote ? 2 : mode.SelectedIndex;
            bool study = operation == 2;
            if (!CanAsk) return;
            bool campus = profile.SelectedIndex == 0;
            AiConfig cfg = Providers.Load(campus);
            if (String.IsNullOrWhiteSpace(cfg.BaseUrl) || String.IsNullOrWhiteSpace(cfg.Model) ||
                campus && String.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                SetStatus("请先保存" + profile.Text + "的配置");
                Dialogs.Settings(this, campus);
                cfg = Providers.Load(campus);
                if (String.IsNullOrWhiteSpace(cfg.BaseUrl) || String.IsNullOrWhiteSpace(cfg.Model) ||
                    campus && String.IsNullOrWhiteSpace(cfg.ApiKey)) return;
            }
            var disk = study ? null : ProjectFiles.Read(root, source.Relative);
            if (!study && !ProjectFiles.Same(disk.Bytes, source.Bytes))
            {
                if (dirty) SetStatus("磁盘文件已变化，当前草稿已保留，请先核对后再发送。");
                else { ResetDiscussion(); ShowSource(disk); SetStatus("已载入磁盘上更新的文件，请核对后重新发送。"); }
                return;
            }
            if (!study && dirty)
            {
                string text = ProjectFiles.PrepareManual(disk, editor.Box.Text);
                disk = new SourceFile(disk.Root, disk.Relative, text, ProjectFiles.Encode(disk, text), disk.Preamble, disk.Encoding);
            }
            string task = question.Text.Trim();
            if (task.Length == 0) task = new[] { "优化当前代码，保留老师的模板结构，说明修改原因和验证方法。", "排查当前代码中的错误，给出触发示例和修复方法。", "这段内容是什么意思？请结合当前材料举一个例子。" }[operation];
            var context = new List<SourceFile>();
            foreach (string f in related)
            {
                if (study && note != null && String.Equals(Path.Combine(root, f), note.FullPath, StringComparison.OrdinalIgnoreCase)) continue;
                context.Add(ProjectFiles.Read(root, f));
            }
            bool pair = study && pairMaterial.Checked && source != null && note != null;
            string subject = ReadingNote ? note.Name : source.Relative;
            string prompt = study ? Assistant.StudyPrompt(subject, ReadingNote ? note.Text : editor.Box.Text,
                ReadingNote ? noteView.SelectedText : editor.Box.SelectedText, pair ? (ReadingNote ? source.Relative : note.Name) : null,
                pair ? (ReadingNote ? editor.Box.Text : note.Text) : null, context, task, discussion, ReadingNote) :
                Assistant.Prompt(disk, context, task, discussion);
            var grant = study ? default(AiRequestGrant) : CaptureAiGrant();
            var tokenSource = new CancellationTokenSource(); running = tokenSource; proposal = null;
            allowEditingDuringRequest = true;
            int requestDiscussion = discussionVersion;
            string label = profile.Text + " · " + cfg.Model + " · " + subject;
            AddMessage("你  /  " + subject, task); question.Clear(); UpdateControls();
            SetStatus("正在请求 " + label + "，已附 " + (1 + context.Count + (pair ? 1 : 0)) + " 份材料…");
            var token = tokenSource.Token;
            Task.Factory.StartNew(delegate {
                Suggestion result = null; string error = null;
                try { result = Assistant.Parse(operation, Providers.Chat(cfg, Assistant.Instruction(operation), prompt, token)); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate {
                        try
                        {
                            if (running != tokenSource || IsDisposed || Disposing) return;
                            running = null; allowEditingDuringRequest = false;
                            if (requestDiscussion != discussionVersion) return;
                            if (token.IsCancellationRequested) { question.Text = task; AddMessage("工作台", "请求已取消。"); SetStatus("已取消请求"); }
                            else if (error != null) { question.Text = task; AddMessage("请求未完成", error); SetStatus(error); }
                            else
                            {
                                AddMessage(label, result.Summary);
                                discussion += "\n学生：" + task + "\n助教：" + result.Summary;
                                if (discussion.Length > 4000) discussion = discussion.Substring(discussion.Length - 4000);
                                if (study) SetStatus("回答已完成");
                                else HandleSingleFileSuggestion(disk, result.Code, grant);
                            }
                        }
                        catch (Exception ex) { AddMessage("工作台", ex.Message); SetStatus(ex.Message); }
                        finally { tokenSource.Dispose(); if (!IsDisposed && !Disposing) UpdateControls(); }
                    });
                }
                catch (InvalidOperationException) { tokenSource.Dispose(); }
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Alt | Keys.OemQuestion) && editor.Box.Focused)
            { RequestCompletionNow(); return true; }
            if (keys == Keys.F5 && root != null) { ShowWorkbench(); Attempt(RunPython); return true; }
            if (keys == (Keys.Shift | Keys.F5) && (session != null || checkingPython)) { StopPython(); return true; }
            if (keys == (Keys.Alt | Keys.Q)) { FocusQuestion(); return true; }
            if (keys == (Keys.Control | Keys.Shift | Keys.O) && running == null) { BrowseNote(); return true; }
            if (keys == (Keys.Control | Keys.S) && !ReadingNote && source != null && EditingAllowed)
            { Attempt(delegate { SaveManual(); }); return true; }
            if (keys == (Keys.Control | Keys.Enter) && CanAsk && running == null)
            { Attempt(StartOrCancel); return true; }
            if (keys == (Keys.Control | Keys.O) && running == null) { Browse(); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }
    }
}
