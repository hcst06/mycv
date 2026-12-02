using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CoursePilot
{
    // A grant belongs to the request that produced the proposal. Re-selecting a more
    // permissive mode cannot restore a permission revoked while that proposal was pending.
    internal struct AiRequestGrant
    {
        internal readonly AiPermissionMode Mode;
        internal readonly long ReadOnlyRevision, DefaultRevision, AutoReviewRevision;

        internal AiRequestGrant(AiPermissionMode mode, long readOnlyRevision, long defaultRevision, long autoReviewRevision)
        {
            Mode = mode; ReadOnlyRevision = readOnlyRevision; DefaultRevision = defaultRevision; AutoReviewRevision = autoReviewRevision;
        }
    }

    internal partial class MainWindow
    {
        private AiPermissionMode activePermission = AiPermissions.Load(Workspace.Local);
        private long readOnlyRevision, defaultRevision, autoReviewRevision;
        private AiPermissionMode ActivePermission { get { return activePermission; } }

        private AiRequestGrant CaptureAiGrant()
        {
            return new AiRequestGrant(activePermission, readOnlyRevision, defaultRevision, autoReviewRevision);
        }

        private AiWriteDecision DecideAiWrite(AiRequestGrant grant, IList<ProjectChange> changes)
        {
            AiPermissionMode allowedNow = activePermission;
            if (readOnlyRevision != grant.ReadOnlyRevision) allowedNow = AiPermissionMode.ReadOnly;
            else if (allowedNow != AiPermissionMode.ReadOnly && defaultRevision != grant.DefaultRevision)
                allowedNow = AiPermissionMode.Default;
            else if (allowedNow == AiPermissionMode.FullAccess && autoReviewRevision != grant.AutoReviewRevision)
                allowedNow = AiPermissionMode.AutoReview;
            return AiPermissions.ForChanges(grant.Mode, allowedNow, changes);
        }

        private bool SetAiPermission(AiPermissionMode mode)
        {
            if (mode == activePermission) return true;
            if (!Enum.IsDefined(typeof(AiPermissionMode), mode)) return false;
            if (mode == AiPermissionMode.FullAccess && MessageBox.Show(this,
                "允许 AI 在当前打开的项目内直接修改或新建文件？\n\n项目建议、“优化代码”和“排查错误”的修改可以自动写入，写入后可撤销。此选择将保存在当前 Windows 账户，直到你再次切换权限。",
                "启用完整访问权限", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK)
                return false;
            // Apply the session restriction immediately, even if the settings disk is full.
            activePermission = mode;
            switch (mode)
            {
                case AiPermissionMode.ReadOnly: readOnlyRevision++; break;
                case AiPermissionMode.Default: defaultRevision++; break;
                case AiPermissionMode.AutoReview: autoReviewRevision++; break;
            }
            RefreshPermissionPicker();
            try { AiPermissions.Save(Workspace.Local, mode); }
            catch (IOException) { SetStatus("AI 权限已在此窗口生效，未能保存到当前账户。"); return true; }
            catch (UnauthorizedAccessException) { SetStatus("AI 权限已在此窗口生效，当前账户无法保存此设置。"); return true; }
            SetStatus("已切换 AI 权限");
            return true;
        }

        private bool ConfirmAiWriteOnce(IList<ProjectChange> changes)
        {
            var paths = new List<string>();
            foreach (var change in changes) paths.Add((change.IsNew ? "新建  " : "修改  ") + change.Relative);
            return ConfirmAiFileOperation("只读权限 · 单次写入", "仅允许 AI 本次写入以下文件？", paths);
        }

        private bool ConfirmAiUndoOnce(IList<string> paths)
        {
            if (activePermission != AiPermissionMode.ReadOnly) return true;
            return ConfirmAiFileOperation("只读权限 · 单次撤销", "仅允许本次撤销 AI 对以下文件的修改？", paths);
        }

        private bool ConfirmAiFileOperation(string title, string action, IList<string> paths)
        {
            var message = new StringBuilder(action);
            message.AppendLine().AppendLine(root);
            foreach (string path in paths) message.AppendLine(path);
            message.AppendLine().Append("此批准仅对上列文件的这次操作有效。");
            return MessageBox.Show(this, message.ToString(), title, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }
    }
}
