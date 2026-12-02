using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CoursePilot
{
    internal partial class MainWindow
    {
        private readonly DraftStore localDraft = new DraftStore(Workspace.Local);
        private readonly Timer draftTimer = new Timer { Interval = 750 };
        private bool draftAttached;

        private void InitializeDrafts()
        {
            draftTimer.Tick += delegate { PersistLocalDraft(); };
            Deactivate += delegate { if (draftTimer.Enabled) PersistLocalDraft(); };
            Disposed += delegate { draftTimer.Dispose(); localDraft.Dispose(); };
        }

        private void ScheduleLocalDraft()
        {
            // Do not restart an active timer: continuous typing must also reach disk.
            if (draftAttached && !draftTimer.Enabled) draftTimer.Start();
        }

        private void PersistLocalDraft()
        {
            draftTimer.Stop();
            if (draftAttached && dirty && source != null)
                AccessDraft(delegate { localDraft.Write(editor.Box.Text); });
        }

        private void ClearLocalDraft()
        {
            draftTimer.Stop();
            if (draftAttached) AccessDraft(localDraft.Clear);
        }

        private bool AccessDraft(Action action)
        {
            try { action(); return true; }
            catch (IOException ex) { SetStatus("本机草稿：" + ex.Message); }
            catch (UnauthorizedAccessException ex) { SetStatus("本机草稿：" + ex.Message); }
            catch (InvalidDataException ex) { SetStatus("本机草稿：" + ex.Message); }
            catch (DecoderFallbackException ex) { SetStatus("本机草稿：" + ex.Message); }
            catch (EncoderFallbackException ex) { SetStatus("本机草稿：" + ex.Message); }
            return false;
        }

        private string OpenLocalDraft(SourceFile next, bool recover)
        {
            draftTimer.Stop();
            draftAttached = AccessDraft(delegate { localDraft.Open(next, recover); }) && next != null;
            if (!draftAttached || !recover) return null;

            string text = null;
            bool diskChanged = false;
            if (!AccessDraft(delegate { text = localDraft.Read(out diskChanged); }))
            {
                // Keep an unreadable recovery file intact; future edits use their own file.
                draftAttached = AccessDraft(delegate { localDraft.Open(next, false); });
                return null;
            }
            if (text == null) return null;
            if (EditorText(text) == EditorText(next.Text)) { ClearLocalDraft(); return null; }

            string message = "发现“" + next.Relative + "”未保存的本机草稿。";
            if (diskChanged) message += "\n磁盘文件在草稿写入后有过修改。手动保存时可以审阅两个版本的差异。";
            message += "\n\n选“是”将草稿恢复到编辑器，磁盘文件保持原状。选“否”将删除这份草稿，打开磁盘版本。";
            if (MessageBox.Show(this, message, "恢复上次编辑", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) == DialogResult.Yes) return text;
            ClearLocalDraft();
            return null;
        }

        private bool ChooseRunVersion()
        {
            if (!dirty || source == null) return true;
            using (var dialog = new Form {
                Text = "选择运行版本", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                AutoScaleMode = AutoScaleMode.Font, ClientSize = new Size(475, 143), Font = Font, BackColor = Color.White
            })
            {
                var layout = Design.Table(1, 2);
                layout.Padding = new Padding(16, 11, 16, 9); Design.Col(layout, -1);
                Design.Row(layout, -1); Design.Row(layout, 43);
                var message = Design.Label("“" + source.Relative + "”有未保存的编辑。运行磁盘上的版本可保留当前草稿。", 10, Design.Ink, false);
                layout.Controls.Add(message, 0, 0);
                var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
                Button cancel = Design.Button("取消", false); cancel.Width = 65; cancel.DialogResult = DialogResult.Cancel;
                Button saved = Design.Button("运行已保存版本（保留草稿）", false); saved.Width = 190; saved.DialogResult = DialogResult.No;
                Button write = Design.Button("保存并运行", true); write.Width = 100; write.DialogResult = DialogResult.Yes;
                actions.Controls.Add(cancel); actions.Controls.Add(saved); actions.Controls.Add(write);
                layout.Controls.Add(actions, 0, 1); dialog.Controls.Add(layout);
                dialog.AcceptButton = write; dialog.CancelButton = cancel;
                DialogResult result = dialog.ShowDialog(this);
                if (result == DialogResult.Yes) return SaveManual();
                return result == DialogResult.No;
            }
        }
    }
}
