using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private readonly CheckBox completionToggle = new CompletionSwitch();
        private Label completionHint;
        private readonly System.Windows.Forms.Timer typingPause = new System.Windows.Forms.Timer { Interval = 520 };
        private readonly System.Windows.Forms.Timer suggestionDeadline = new System.Windows.Forms.Timer { Interval = 20000 };
        private CancellationTokenSource suggestionRequest;
        private int completionRevision, completionCaret = -1;
        private bool completionClosed;
        private DateTime retryCompletionAfter;
        private string lastCompletionError;

        private void InitializeCompletion()
        {
            string preference = Path.Combine(Workspace.Local, "tab-completion.txt");
            completionToggle.Checked = true;
            try { if (File.Exists(preference)) completionToggle.Checked = File.ReadAllText(preference).Trim() != "off"; }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            completionToggle.CheckedChanged += delegate {
                ResetCompletionProvider();
                try
                {
                    Directory.CreateDirectory(Workspace.Local);
                    File.WriteAllText(preference, completionToggle.Checked ? "on" : "off");
                }
                catch (IOException) { SetStatus("Tab 补全开关已在本次使用中生效，设置未能保存。"); }
                catch (UnauthorizedAccessException) { SetStatus("Tab 补全开关已在本次使用中生效，当前目录无法保存设置。"); }
            };
            typingPause.Tick += delegate { typingPause.Stop(); StartCompletion(false); };
            suggestionDeadline.Tick += delegate {
                InvalidateCompletion(); PauseCompletionRequests("模型响应超时");
            };
            editor.Box.TextChanged += delegate {
                if (editor.IsComposing) { InvalidateCompletion(); return; }
                QueueCompletion();
            };
            editor.Box.SelectionChanged += delegate {
                if (completionCaret >= 0 && (editor.Box.SelectionStart != completionCaret || editor.Box.SelectionLength != 0))
                    InvalidateCompletion();
            };
            editor.Box.LostFocus += delegate { InvalidateCompletion(); };
            editor.CompletionDismissed += delegate { InvalidateCompletion(); };
            editor.CompletionAccepted += delegate { InvalidateCompletion(); };
            editor.CompositionChanged += delegate {
                if (editor.IsComposing) InvalidateCompletion();
                else QueueCompletion(); // Some IMEs commit without a managed TextChanged notification.
            };
            studyTabs.SelectedIndexChanged += delegate { InvalidateCompletion(); };
            Deactivate += delegate { InvalidateCompletion(); };
            Disposed += delegate { StopCompletion(); };
        }

        private bool CanComplete()
        {
            return !completionClosed && completionToggle.Checked && source != null && !filling && !changingTree &&
                running == null && !ReadingNote && editor.Box.Focused && !editor.Box.ReadOnly &&
                !editor.IsComposing && editor.Box.SelectionLength == 0;
        }

        private void CompletionMessage(string text, string details)
        {
            if (completionHint == null || completionClosed) return;
            completionHint.Text = text; tips.SetToolTip(completionHint, details ?? text);
        }

        private void InvalidateCompletion()
        {
            if (completionClosed) return;
            ++completionRevision; completionCaret = -1;
            typingPause.Stop(); suggestionDeadline.Stop();
            var old = suggestionRequest; suggestionRequest = null;
            if (old != null) old.Cancel();
            if (!editor.IsDisposed) editor.ClearCompletion();
            CompletionMessage("", "");
        }

        private void ResetCompletionProvider()
        {
            retryCompletionAfter = DateTime.MinValue; lastCompletionError = null; InvalidateCompletion();
        }

        private void PauseCompletionRequests(string reason)
        {
            retryCompletionAfter = DateTime.UtcNow.AddSeconds(25); lastCompletionError = reason;
            CompletionMessage("AI 补全暂缓 · Alt+/ 重试", reason + "。本地词补全仍可使用。");
        }

        private void QueueCompletion()
        {
            InvalidateCompletion();
            if (completionClosed || filling || changingTree || !completionToggle.Checked || !editor.Box.Focused || !IsHandleCreated) return;
            int stamp = completionRevision;
            // Rich Edit can notify text and caret in either order. Snapshot the settled caret after this edit.
            BeginInvoke((MethodInvoker)delegate {
                if (stamp != completionRevision || !CanComplete()) return;
                completionCaret = editor.Box.SelectionStart; typingPause.Start();
            });
        }

        private void RequestCompletionNow()
        {
            InvalidateCompletion();
            if (!completionToggle.Checked) { SetStatus("打开底部「Tab 补全」后，可用 Alt+/ 请求建议。"); return; }
            if (!CanComplete()) return;
            completionCaret = editor.Box.SelectionStart; StartCompletion(true);
        }

        private void StartCompletion(bool manual)
        {
            if (!CanComplete() || completionCaret != editor.Box.SelectionStart || suggestionRequest != null) return;
            string buffer = editor.Box.Text;
            int caret = completionCaret;
            var document = source;
            if (!CodeCompletion.ShouldRequest(document.Relative, buffer, caret))
            {
                if (manual) CompletionMessage("当前位置暂无补全", "可在模板源码中输入部分语句后重试。");
                return;
            }
            bool campus = profile.SelectedIndex == 0;
            bool backoff = !manual && DateTime.UtcNow < retryCompletionAfter;
            int stamp = completionRevision;
            var request = new CancellationTokenSource();
            CancellationToken token = request.Token;
            suggestionRequest = request; suggestionDeadline.Start();
            CompletionMessage("正在补全…", "可继续输入，或按 Esc 忽略此次请求。");

            Task.Factory.StartNew(delegate {
                string insertion = null, error = null;
                bool local = false;
                try
                {
                    token.ThrowIfCancellationRequested();
                    insertion = CodeCompletion.LocalSuffix(document.Relative, buffer, caret);
                    local = !String.IsNullOrEmpty(insertion);
                    if (!local && !backoff)
                    {
                        token.ThrowIfCancellationRequested();
                        var config = Providers.Load(campus);
                        if (String.IsNullOrWhiteSpace(config.BaseUrl) || String.IsNullOrWhiteSpace(config.Model) ||
                            (campus && String.IsNullOrWhiteSpace(config.ApiKey)))
                            error = "请先在「接口设置」配置当前模型";
                        else insertion = CodeCompletion.Suggest(config, document.Relative, buffer, caret, token);
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { error = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate {
                        try
                        {
                            if (stamp != completionRevision || request != suggestionRequest) return;
                            suggestionRequest = null; suggestionDeadline.Stop();
                            if (token.IsCancellationRequested || !CanComplete() || source != document ||
                                editor.Box.SelectionStart != caret || (profile.SelectedIndex == 0) != campus ||
                                !String.Equals(buffer, editor.Box.Text, StringComparison.Ordinal))
                            { InvalidateCompletion(); return; }
                            if (error != null) { PauseCompletionRequests(error); return; }
                            if (!local && !backoff) { retryCompletionAfter = DateTime.MinValue; lastCompletionError = null; }
                            if (!String.IsNullOrEmpty(insertion) && editor.ShowCompletion(insertion))
                            {
                                CompletionMessage("Tab 接受 · Esc 忽略", local ? "当前文件中已有的标识符" : "来自" + profile.Text + "的代码建议");
                                return;
                            }
                            CompletionMessage(backoff ? "AI 补全暂缓 · Alt+/ 重试" : manual ? "暂无建议" : "", backoff ? lastCompletionError : "");
                        }
                        finally { request.Dispose(); }
                    });
                }
                catch (InvalidOperationException) { request.Dispose(); }
            }, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
        }

        private void StopCompletion()
        {
            if (completionClosed) return;
            InvalidateCompletion(); completionClosed = true;
            typingPause.Dispose(); suggestionDeadline.Dispose();
        }
    }
}
