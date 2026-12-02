using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private sealed class ProjectTurn
        {
            internal string Speaker, Body;
            internal bool IncludeInPrompt;
        }

        private sealed class ProjectProposal
        {
            internal string Request;
            internal AiRequestGrant Grant;
            internal List<ProjectChange> Changes;
        }

        private readonly List<ProjectTurn> projectTurns = new List<ProjectTurn>();
        private readonly Stack<AppliedProjectChanges> projectUndos = new Stack<AppliedProjectChanges>();
        private readonly List<ProjectProposal> projectProposals = new List<ProjectProposal>();
        private string projectStateRoot;
        private TableLayoutPanel assistantLayout, projectActions;
        private Button projectReview, projectUndo;
        private readonly ContextMenuStrip projectProposalPicker = new ContextMenuStrip { AccessibleName = "选择待审阅的项目修改" };
        private bool ProjectMode { get { return mode.SelectedIndex == 3; } }

        private void BuildProjectActions(TableLayoutPanel panel)
        {
            assistantLayout = panel;
            projectActions = Design.Table(2, 1);
            projectActions.Margin = System.Windows.Forms.Padding.Empty;
            Design.Col(projectActions, -1); Design.Col(projectActions, -1); Design.Row(projectActions, -1);
            projectReview = StudioStyle.IconButton("审阅项目修改", "file", false);
            projectUndo = StudioStyle.IconButton("撤销上次应用", "refresh", false);
            projectReview.Dock = projectUndo.Dock = DockStyle.Fill;
            projectReview.Margin = projectUndo.Margin = new Padding(0, 0, 2, 3);
            projectReview.Click += delegate { Attempt(ReviewProjectChanges); };
            projectReview.Disposed += delegate { projectProposalPicker.Dispose(); };
            projectUndo.Click += delegate { Attempt(UndoProjectChanges); };
            projectActions.Controls.Add(projectReview, 0, 0); projectActions.Controls.Add(projectUndo, 1, 0);
            projectActions.Visible = false;
            var host = new Panel { Dock = DockStyle.Fill, Margin = System.Windows.Forms.Padding.Empty };
            host.Controls.Add(review); host.Controls.Add(projectActions); panel.Controls.Add(host, 0, 4);
        }

        private void UpdateProjectActions()
        {
            if (projectActions == null || projectReview == null) return;
            bool batch = ProjectMode && (projectProposals.Count != 0 || projectUndos.Count != 0);
            projectReview.Enabled = running == null && projectProposals.Count != 0;
            projectReview.Text = projectProposals.Count > 1 ? "审阅修改 (" + projectProposals.Count + ")" : "审阅项目修改";
            projectUndo.Enabled = running == null && projectUndos.Count != 0;
            projectActions.Visible = batch;
            review.Visible = !ProjectMode && review.Enabled;
            assistantLayout.RowStyles[4].Height = batch || (!ProjectMode && review.Enabled) ? 33 : 0;
        }

        private bool ShowProjectScope()
        {
            if (!ProjectMode) return false;
            scope.Text = root == null ? "先打开项目文件夹" : "提问范围：整个项目 · 使用已保存的文件";
            tips.SetToolTip(scope, scope.Text);
            return true;
        }

        private void UpdateProjectControls()
        {
            if (projectActions == null) return;
            pairMaterial.Visible = !ProjectMode;
            assistantLayout.RowStyles[2].Height = ProjectMode ? 0 : 25;
            if (ProjectMode)
            {
                references.Text = "查看上下文"; references.Enabled = root != null && running == null;
                tips.SetToolTip(references, "查看本次请求将包含的文件与节选范围");
            }
            UpdateProjectActions();
        }

        private void ClearProjectConversation()
        {
            projectTurns.Clear(); projectProposals.Clear();
            UpdateProjectActions();
        }

        private void BindProjectState(string nextRoot)
        {
            if (String.Equals(projectStateRoot, nextRoot, StringComparison.OrdinalIgnoreCase)) return;
            projectStateRoot = nextRoot; projectUndos.Clear(); ClearProjectConversation();
        }

        private void RenderProjectDiscussion()
        {
            if (projectTurns.Count == 0)
                AddMessage("课程助教", "可以问整个项目，也可以描述想增加的功能。跨文件修改按当前权限处理。");
            foreach (var turn in projectTurns) AddMessage(turn.Speaker, turn.Body);
        }

        private void AddProjectTurn(string who, string body, bool includeInPrompt)
        {
            projectTurns.Add(new ProjectTurn { Speaker = who, Body = body, IncludeInPrompt = includeInPrompt });
            if (projectTurns.Count > 24) projectTurns.RemoveAt(0);
            if (ProjectMode) AddMessage(who, body);
        }

        private string ProjectHistory()
        {
            var result = new StringBuilder();
            foreach (var turn in projectTurns)
                if (turn.IncludeInPrompt) result.AppendLine(turn.Speaker).AppendLine(turn.Body);
            return result.Length > 4000 ? result.ToString(result.Length - 4000, 4000) : result.ToString();
        }

        private void PreviewProjectContext() { RunProjectQuery(true); }
        private void StartProjectRequest() { RunProjectQuery(false); }

        private void RunProjectQuery(bool previewOnly)
        {
            if (root == null || running != null) return;
            string task = question.Text.Trim();
            if (previewOnly && task.Length == 0) task = "查看项目文件";
            if (!previewOnly && task.Length == 0) { SetStatus("请先输入项目问题或想增加的功能。"); question.Focus(); return; }
            bool campus = profile.SelectedIndex == 0;
            AiConfig config = null;
            if (!previewOnly)
            {
                config = Providers.Load(campus);
                if (String.IsNullOrWhiteSpace(config.BaseUrl) || String.IsNullOrWhiteSpace(config.Model) ||
                    (campus && String.IsNullOrWhiteSpace(config.ApiKey)))
                {
                    Dialogs.Settings(this, campus);
                    config = Providers.Load(campus);
                    if (String.IsNullOrWhiteSpace(config.BaseUrl) || String.IsNullOrWhiteSpace(config.Model) ||
                        (campus && String.IsNullOrWhiteSpace(config.ApiKey))) return;
                }
            }
            string folder = root, active = source == null ? null : source.Relative;
            string history = ProjectHistory(), label = previewOnly ? "" : profile.Text + " · " + config.Model;
            var grant = previewOnly ? default(AiRequestGrant) : CaptureAiGrant();
            var request = new CancellationTokenSource();
            CancellationToken token = request.Token;
            running = request; allowEditingDuringRequest = true; InvalidateCompletion();
            if (!previewOnly)
            {
                AddProjectTurn("你  /  整个项目", task, true);
                question.Clear();
            }
            UpdateControls(); SetStatus(previewOnly ? "正在整理项目上下文…" : "正在读取已保存的项目文件并提问…");
            Task.Factory.StartNew(delegate {
                ProjectContext context = null;
                ProjectAnswer result = null;
                string error = null;
                try
                {
                    context = ProjectContext.Build(folder, active, task, history, true, token);
                    if (!previewOnly)
                        result = context.Parse(Providers.Chat(config, ProjectContext.Instruction(true), context.Prompt, token));
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate {
                        try
                        {
                            if (running != request || IsDisposed || Disposing) return;
                            running = null; allowEditingDuringRequest = false; UpdateControls();
                            if (!String.Equals(folder, root, StringComparison.OrdinalIgnoreCase)) return;
                            if (token.IsCancellationRequested || error != null)
                            {
                                if (!previewOnly)
                                {
                                    question.Text = task;
                                    AddProjectTurn("工作台", error ?? "已取消项目请求。", false);
                                }
                                SetStatus(error ?? "已取消"); return;
                            }
                            if (previewOnly)
                            {
                                SetStatus(context.Coverage);
                                Dialogs.ShowProjectInventory(this, context.DisplayInventory);
                                return;
                            }
                            AddProjectTurn(label, result.Summary, true);
                            AddProjectTurn("项目上下文", context.Coverage, false);
                            if (result.Changes.Count == 0) SetStatus("项目回答已完成");
                            else ReceiveProjectChanges(task, grant, result.Changes);
                        }
                        catch (Exception ex) { SetStatus(ex.Message); }
                        finally { request.Dispose(); if (!IsDisposed && !Disposing) UpdateControls(); }
                    });
                }
                catch (InvalidOperationException) { request.Dispose(); }
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }

        private void ProtectProjectDraft(IEnumerable<string> paths)
        {
            if (!dirty || source == null) return;
            foreach (string path in paths)
                if (String.Equals(path.Replace('/', '\\'), source.Relative.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("“" + source.Relative + "”有未保存的编辑。请先处理草稿，再应用或撤销项目修改。");
        }

        private static bool OverlappingTargets(string first, string second)
        {
            return String.Equals(first, second, StringComparison.OrdinalIgnoreCase) ||
                first.StartsWith(second + "\\", StringComparison.OrdinalIgnoreCase) ||
                second.StartsWith(first + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private bool OverlapsPending(List<ProjectChange> changes)
        {
            foreach (var earlier in projectProposals)
                foreach (var old in earlier.Changes)
                    foreach (var next in changes)
                        if (OverlappingTargets(old.Relative, next.Relative)) return true;
            return false;
        }

        private void ReceiveProjectChanges(string task, AiRequestGrant grant, List<ProjectChange> changes)
        {
            var proposal = new ProjectProposal { Request = task, Grant = grant, Changes = changes };
            bool overlaps = OverlapsPending(changes);
            projectProposals.Add(proposal);
            var decision = DecideAiWrite(grant, changes);
            string reason = "等待审阅";
            if (decision == AiWriteDecision.Apply && !overlaps)
            {
                try { ApplyProjectSelection(proposal, new List<ProjectChange>(changes), true); return; }
                catch (Exception ex) { reason = "自动写入未完成，" + ex.Message; }
            }
            else if (overlaps) reason = "与待审阅的另一组修改涉及相同文件，请选择要应用的方案";
            else if (decision == AiWriteDecision.ApproveOnce) reason = "本次写入需要单次授权";
            AddProjectTurn("工作台", reason + "。点击「审阅项目修改」查看 " + changes.Count + " 个文件的差异。", false);
            SetStatus(reason);
        }

        private void ReviewProjectChanges()
        {
            if (running != null || projectProposals.Count == 0) return;
            if (projectProposals.Count == 1) { ReviewProjectProposal(projectProposals[0]); return; }
            while (projectProposalPicker.Items.Count > 0) projectProposalPicker.Items[0].Dispose();
            foreach (var proposal in projectProposals)
            {
                string caption = proposal.Request.Replace("\r", " ").Replace("\n", " ").Replace("&", "&&");
                if (caption.Length > 55) caption = caption.Substring(0, 55) + "…";
                var item = projectProposalPicker.Items.Add(caption + " (" + proposal.Changes.Count + " 个文件)");
                item.Tag = proposal; item.ToolTipText = proposal.Request;
                item.Click += delegate(object sender, EventArgs e) {
                    var chosen = (ProjectProposal)((ToolStripItem)sender).Tag;
                    projectProposalPicker.Close();
                    BeginInvoke((MethodInvoker)delegate { Attempt(delegate { ReviewProjectProposal(chosen); }); });
                };
            }
            projectProposalPicker.Show(projectReview, 0, projectReview.Height);
        }

        private void ReviewProjectProposal(ProjectProposal proposal)
        {
            if (running != null || !projectProposals.Contains(proposal)) return;
            var selected = Dialogs.ReviewProject(this, proposal.Changes, proposal.Request);
            if (selected == null || selected.Count == 0) return;
            ApplyProjectSelection(proposal, selected, false);
        }

        private void ApplyProjectSelection(ProjectProposal proposal, List<ProjectChange> selected, bool automatic)
        {
            var paths = selected.ConvertAll(delegate(ProjectChange c) { return c.Relative; });
            ProtectProjectDraft(paths);
            var decision = DecideAiWrite(proposal.Grant, selected);
            if (automatic && decision != AiWriteDecision.Apply) throw new InvalidOperationException("当前权限要求先审阅修改。");
            if (decision == AiWriteDecision.ApproveOnce && !ConfirmAiWriteOnce(selected)) return;
            var applied = ProjectChanges.Apply(root, selected);
            projectUndos.Push(applied);
            proposal.Changes.RemoveAll(delegate(ProjectChange c) { return selected.Contains(c); });
            if (proposal.Changes.Count == 0) projectProposals.Remove(proposal);
            foreach (string path in applied.Paths) backups.Remove(path);
            AddProjectTurn("工作台", (automatic ? "已自动写入 " : "已写入 ") + String.Join("、", applied.Paths.ToArray()) + "。", true);
            try { UpdateControls(); RefreshAfterProjectWrite(); }
            catch (Exception ex) { SetStatus("文件已写入。刷新项目失败，" + ex.Message); return; }
            SetStatus("已" + (automatic ? "自动" : "") + "应用 " + applied.Count + " 个文件的修改");
        }

        private void UndoProjectChanges()
        {
            if (running != null || projectUndos.Count == 0) return;
            var applied = projectUndos.Peek();
            ProtectProjectDraft(applied.Paths);
            if (ActivePermission == AiPermissionMode.ReadOnly)
            {
                if (!ConfirmAiUndoOnce(applied.Paths)) return;
            }
            else if (MessageBox.Show(this, "撤销上次应用的 " + applied.Count + " 个文件的修改？\n" + String.Join("、", applied.Paths.ToArray()),
                "撤销项目修改", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            applied.Undo(); projectUndos.Pop();
            foreach (string path in applied.Paths) backups.Remove(path);
            AddProjectTurn("工作台", "已撤销上次应用的项目修改。", true);
            UpdateControls(); RefreshAfterProjectWrite(); SetStatus("已撤销上次项目修改");
        }

        private void RefreshAfterProjectWrite()
        {
            RefreshProjectTreeOnly(source == null ? null : source.Relative);
            if (dirty) return;
            string path = tree.SelectedNode == null ? null : tree.SelectedNode.Tag as string;
            if (path == null) { if (source != null) ShowSource(null); return; }
            var fresh = ProjectFiles.Read(root, path);
            if (source == null || !String.Equals(source.Relative, path, StringComparison.OrdinalIgnoreCase) ||
                !ProjectFiles.Same(source.Bytes, fresh.Bytes)) ShowSource(fresh);
        }
    }
}
